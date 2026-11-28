using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CyanNook.Core
{
    /// <summary>
    /// ディスプレイ（部屋の中の Quad）に映すもの
    /// </summary>
    public enum DisplaySourceMode
    {
        /// <summary>何も映さない</summary>
        Off = 0,
        /// <summary>ユーザーの Web カメラ</summary>
        WebCam = 1,
        /// <summary>画面共有（PC: ブラウザの getDisplayMedia / モバイル: 背面カメラ）</summary>
        ScreenCapture = 2,
        /// <summary>URL の静止画を一定間隔で取り直す（Home Assistant の camera_proxy 等）</summary>
        UrlSnapshot = 3,
        /// <summary>URL の MJPEG ストリーム</summary>
        UrlMjpeg = 4,
    }

    /// <summary>
    /// ディスプレイ1 / 2（部屋の中の Quad）の表示制御。1つのディスプレイが
    /// WebCam / 画面共有 / URL の静止画 / URL の MJPEG のどれでも映せる。
    ///
    /// - WebCam と画面共有は機器（カメラ・共有ストリーム）が1つしか無いため、2つのディスプレイで
    ///   同時には選べない（後から選んだ方を拒否する。<see cref="TrySetSource"/>）
    /// - 映した映像は LLM へ別送りしない。キャラクターカメラに映った時だけ見える
    /// - LLM に渡す「見えている物」の説明（SceneObjectDescriptor）を映すものに合わせて書き換える
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class DisplaySurfaceController : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void ScreenCapture_Start(int maxWidth, int maxHeight, string callbackObjectName, string callbackMethodName);
        [DllImport("__Internal")] private static extern void ScreenCapture_Stop();
        [DllImport("__Internal")] private static extern int ScreenCapture_IsCapturing();
        [DllImport("__Internal")] private static extern int ScreenCapture_GetWidth();
        [DllImport("__Internal")] private static extern int ScreenCapture_GetHeight();
        [DllImport("__Internal")] private static extern int ScreenCapture_UpdateBuffer();
        [DllImport("__Internal")] private static extern IntPtr ScreenCapture_GetBufferPtr();
        [DllImport("__Internal")] private static extern int ScreenCapture_GetBufferSize();
        [DllImport("__Internal")] private static extern void MobileCamera_FindRearCamera();
        [DllImport("__Internal")] private static extern int MobileCamera_IsReady();
        [DllImport("__Internal")] private static extern string MobileCamera_GetLabel();
#endif

        [Header("Display")]
        [Tooltip("ディスプレイ番号（1 または 2）。保存キーと UI の対応に使う")]
        [Range(1, 2)]
        public int displayIndex = 1;

        [Tooltip("映すもの")]
        public DisplaySourceMode sourceMode = DisplaySourceMode.Off;

        [Tooltip("URL モードの映像の URL（CORS と認証は自前の中継側で付ける前提）")]
        public string sourceUrl = "";

        [Tooltip("URL 静止画の取り直し間隔（秒）")]
        public float urlSnapshotInterval = 2f;

        [Header("WebCam")]
        [Tooltip("使用するWebカメラデバイス名（空欄=デフォルトカメラ）")]
        public string webCamDeviceName = "";
        public int webCamWidth = 640;
        public int webCamHeight = 480;
        public int webCamFps = 30;
        [Tooltip("Webカメラの映像を水平反転する（フロントカメラ用）")]
        public bool mirrorWebCam = false;

        [Header("Screen Capture")]
        [Tooltip("画面共有の解像度の上限")]
        public int captureMaxWidth = 640;
        public int captureMaxHeight = 480;

        // ── 全ディスプレイの一覧（WebCam / 画面共有の重複チェック用） ──
        private static readonly List<DisplaySurfaceController> s_all = new List<DisplaySurfaceController>();

        /// <summary>WebCam / 画面共有のように、2つのディスプレイで同時に使えない取得元か</summary>
        public static bool IsExclusive(DisplaySourceMode mode) =>
            mode == DisplaySourceMode.WebCam || mode == DisplaySourceMode.ScreenCapture;

        public static bool IsUrl(DisplaySourceMode mode) =>
            mode == DisplaySourceMode.UrlSnapshot || mode == DisplaySourceMode.UrlMjpeg;

        /// <summary>
        /// 映すものが内部の都合で変わった時（ブラウザ側で画面共有が止められた、共有ダイアログのキャンセル等）。
        /// 設定パネルが表示を合わせるのに使う
        /// </summary>
        public event Action<DisplaySourceMode> OnSourceModeChanged;

        private Renderer _renderer;
        private Material _material;
        private UrlImageSource _urlSource;
        private SceneObjectDescriptor _descriptor;
        private bool _isMobileMode;

        // WebCam（モバイルの画面共有＝背面カメラもこれを使う）
        private WebCamTexture _webCamTexture;

        // 画面共有（PC）
        private Texture2D _captureTexture;
        private bool _isCapturing;
        private bool _waitingForCapture;

        // モバイル背面カメラの検索待ち
        private bool _waitingForRearCamera;
        private float _rearCameraTimeout;
        private const float RearCameraTimeoutSec = 5f;

        /// <summary>モバイルか（画面共有の代わりに背面カメラを使う）</summary>
        public bool IsMobileMode => _isMobileMode;

        /// <summary>何かを映している（または映そうとしている）か</summary>
        public bool IsPlaying =>
            (_webCamTexture != null && _webCamTexture.isPlaying) ||
            _isCapturing ||
            (_urlSource != null && _urlSource.IsPlaying);

        private string SourceKey => displayIndex == 2 ? SettingsKeys.Display2Source : SettingsKeys.Display1Source;
        private string UrlKey => displayIndex == 2 ? SettingsKeys.Display2Url : SettingsKeys.Display1Url;
        private string IntervalKey => displayIndex == 2 ? SettingsKeys.Display2UrlInterval : SettingsKeys.Display1UrlInterval;

        private void Awake()
        {
            // 設定の復元と部品の取得は Awake で済ませる（設定パネルの Start が先に走っても保存値が見えるように）
            _renderer = GetComponent<Renderer>();
            // ?? は UnityEngine.Object の null 判定（エディタの疑似null）を素通りするため明示的に判定する
            _urlSource = GetComponent<UrlImageSource>();
            if (_urlSource == null) _urlSource = gameObject.AddComponent<UrlImageSource>();
            _descriptor = GetComponent<SceneObjectDescriptor>();
            _isMobileMode = Application.isMobilePlatform;

            if (!s_all.Contains(this)) s_all.Add(this);

            LoadSettings();
        }

        private void Start()
        {
#if UNITYROOM_BUILD
            // unityroom版（体験版）では封鎖。UIを隠すだけでは PlayerPrefs 復元・Import で
            // 起動し得るため、ここと StartSource の両方で塞ぐ
            sourceMode = DisplaySourceMode.Off;
#endif
            // 保存値（Import 等）で WebCam / 画面共有が重なっていたら番号の大きい方を止める。
            // 2つの Start の順番は決まっていないため、自分より番号の小さい相手だけを見る
            if (IsExclusive(sourceMode) && FindOtherUsing(sourceMode, onlyLowerIndex: true) != null)
            {
                Debug.LogWarning($"[DisplaySurface{displayIndex}] {sourceMode} is already used by another display, turned off");
                sourceMode = DisplaySourceMode.Off;
                SaveSettings();
                // 設定パネルの Start が先に走っていても表示が合うように知らせる
                OnSourceModeChanged?.Invoke(sourceMode);
            }

            if (_renderer != null) _renderer.enabled = false;
            StartSource();
        }

        private void OnDestroy()
        {
            s_all.Remove(this);
            StopSource();

            if (_captureTexture != null)
            {
                Destroy(_captureTexture);
                _captureTexture = null;
            }
            if (_material != null)
            {
                Destroy(_material);
                _material = null;
            }
        }

        // ─────────────────────────────────────
        // 設定
        // ─────────────────────────────────────

        private void LoadSettings()
        {
            if (PlayerPrefs.HasKey(SourceKey))
            {
                sourceMode = (DisplaySourceMode)Mathf.Clamp(PlayerPrefs.GetInt(SourceKey), 0, 4);
                if (PlayerPrefs.HasKey(UrlKey)) sourceUrl = PlayerPrefs.GetString(UrlKey);
                if (PlayerPrefs.HasKey(IntervalKey)) urlSnapshotInterval = PlayerPrefs.GetFloat(IntervalKey);
            }
            else
            {
                // 旧設定からの引き継ぎ（WebCam / 画面共有の ON/OFF トグル時代）。
                // ディスプレイ1 = 旧 WebCam の面、ディスプレイ2 = 旧 画面共有の面
                string legacyToggle = displayIndex == 2 ? SettingsKeys.ScreenCapture : SettingsKeys.WebCam;
                if (PlayerPrefs.GetInt(legacyToggle, 0) == 1)
                {
                    sourceMode = displayIndex == 2 ? DisplaySourceMode.ScreenCapture : DisplaySourceMode.WebCam;
                }
            }
            urlSnapshotInterval = Mathf.Max(0.5f, urlSnapshotInterval);
        }

        private void SaveSettings()
        {
            PlayerPrefs.SetInt(SourceKey, (int)sourceMode);
            PlayerPrefs.SetString(UrlKey, sourceUrl ?? "");
            PlayerPrefs.SetFloat(IntervalKey, urlSnapshotInterval);
            PlayerPrefs.Save();
        }

        private DisplaySurfaceController FindOtherUsing(DisplaySourceMode mode, bool onlyLowerIndex = false)
        {
            foreach (var other in s_all)
            {
                if (other == null || other == this || other.sourceMode != mode) continue;
                if (onlyLowerIndex && other.displayIndex >= displayIndex) continue;
                return other;
            }
            return null;
        }

        /// <summary>
        /// 映すものを設定して保存し、表示に反映する。
        /// WebCam / 画面共有が他のディスプレイで使用中なら拒否して false を返す（設定は変えない）。
        /// 値が変わらなければ何もしない（入力欄はフォーカスが外れただけでも呼ばれるため）
        /// </summary>
        public bool TrySetSource(DisplaySourceMode mode, string url, float snapshotInterval)
        {
            url = url != null ? url.Trim() : "";
            snapshotInterval = Mathf.Max(0.5f, snapshotInterval);

#if UNITYROOM_BUILD
            if (mode != DisplaySourceMode.Off)
            {
                Debug.LogWarning($"[DisplaySurface{displayIndex}] Display is disabled in unityroom build");
                return false;
            }
#endif

            if (IsExclusive(mode) && mode != sourceMode && FindOtherUsing(mode) != null)
            {
                Debug.LogWarning($"[DisplaySurface{displayIndex}] {mode} is already used by another display");
                return false;
            }

            bool modeChanged = mode != sourceMode;
            bool urlChanged = url != sourceUrl || !Mathf.Approximately(snapshotInterval, urlSnapshotInterval);
            if (!modeChanged && !urlChanged) return true;

            sourceMode = mode;
            sourceUrl = url;
            urlSnapshotInterval = snapshotInterval;
            SaveSettings();

            // URL・間隔の変更は URL を映している時だけ表示に関係する
            if (modeChanged || IsUrl(sourceMode))
            {
                StopSource();
                StartSource();
            }

            Debug.Log($"[DisplaySurface{displayIndex}] Source: {sourceMode}");
            return true;
        }

        /// <summary>内部の都合で何も映さない状態に戻す（保存して通知する）</summary>
        private void FallbackToOff(string reason)
        {
            Debug.LogWarning($"[DisplaySurface{displayIndex}] {sourceMode} stopped: {reason}");
            StopSource();
            sourceMode = DisplaySourceMode.Off;
            SaveSettings();
            UpdateDescriptor();
            OnSourceModeChanged?.Invoke(sourceMode);
        }

        // ─────────────────────────────────────
        // 表示の開始・停止
        // ─────────────────────────────────────

        private void StartSource()
        {
            UpdateDescriptor();

#if UNITYROOM_BUILD
            return;
#else
            switch (sourceMode)
            {
                case DisplaySourceMode.WebCam:
                    StartWebCam(webCamDeviceName, webCamWidth, webCamHeight, webCamFps, mirrorWebCam);
                    break;
                case DisplaySourceMode.ScreenCapture:
                    StartScreenCapture();
                    break;
                case DisplaySourceMode.UrlSnapshot:
                case DisplaySourceMode.UrlMjpeg:
                    _urlSource.Begin(sourceUrl, sourceMode == DisplaySourceMode.UrlMjpeg, urlSnapshotInterval, _renderer);
                    break;
            }
#endif
        }

        private void StopSource()
        {
            if (_urlSource != null) _urlSource.End();

            if (_webCamTexture != null)
            {
                _webCamTexture.Stop();
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }
            _waitingForRearCamera = false;

#if UNITY_WEBGL && !UNITY_EDITOR
            if (_isCapturing || _waitingForCapture)
            {
                ScreenCapture_Stop();
            }
#endif
            _isCapturing = false;
            _waitingForCapture = false;

            if (_renderer != null) _renderer.enabled = false;

            // 画面共有用のテクスチャは次の開始で作り直すので手放す
            if (_captureTexture != null)
            {
                if (_material != null && _material.mainTexture == _captureTexture) _material.mainTexture = null;
                Destroy(_captureTexture);
                _captureTexture = null;
            }
        }

        // ── WebCam ──

        private void StartWebCam(string device, int width, int height, int fps, bool mirror)
        {
            _webCamTexture = string.IsNullOrEmpty(device)
                ? new WebCamTexture(width, height, fps)
                : new WebCamTexture(device, width, height, fps);
            _webCamTexture.Play();
            ShowTexture(_webCamTexture, mirror, false);
            Debug.Log($"[DisplaySurface{displayIndex}] WebCam started: device=\"{_webCamTexture.deviceName}\"");
        }

        // ── 画面共有（PC: getDisplayMedia / モバイル: 背面カメラ） ──

        private void StartScreenCapture()
        {
            if (_isMobileMode)
            {
                _waitingForRearCamera = true;
                _rearCameraTimeout = RearCameraTimeoutSec;
#if UNITY_WEBGL && !UNITY_EDITOR
                // jslib経由でenumerateDevices()を使って背面カメラを検索（結果は Update でポーリング）
                MobileCamera_FindRearCamera();
#else
                StartRearCamera(FindRearCameraDeviceFallback() ?? "");
#endif
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            _waitingForCapture = true;
            // 結果は OnScreenCaptureStartResult（SendMessage）で返る。共有ダイアログはブラウザが出す
            ScreenCapture_Start(captureMaxWidth, captureMaxHeight, gameObject.name, nameof(OnScreenCaptureStartResult));
#else
            Debug.LogWarning($"[DisplaySurface{displayIndex}] Screen capture is only supported in WebGL builds");
#endif
        }

        private void StartRearCamera(string deviceLabel)
        {
            _waitingForRearCamera = false;
            StartWebCam(deviceLabel, captureMaxWidth, captureMaxHeight, 15, false);
        }

        /// <summary>isFrontFacingベースの背面カメラ検索（エディタ用。iOS WebGL では信頼できないため本番は jslib で検索）</summary>
        private static string FindRearCameraDeviceFallback()
        {
            foreach (var device in WebCamTexture.devices)
            {
                if (!device.isFrontFacing) return device.name;
            }
            return null;
        }

        /// <summary>jslib からの画面共有の開始結果（"ok" またはエラーメッセージ）</summary>
        public void OnScreenCaptureStartResult(string result)
        {
            if (sourceMode != DisplaySourceMode.ScreenCapture || !_waitingForCapture) return;

            if (result == "ok")
            {
                InitializeCapture();
            }
            else
            {
                // 共有ダイアログのキャンセル・起動時（ユーザー操作なし）の自動開始失敗など
                _waitingForCapture = false;
                FallbackToOff(result);
            }
        }

        /// <summary>ユーザーがブラウザ側で画面共有を止めた時の通知</summary>
        public void OnScreenCaptureStopped(string unused)
        {
            if (sourceMode != DisplaySourceMode.ScreenCapture) return;
            FallbackToOff("stopped by user (browser)");
        }

        private void InitializeCapture()
        {
            if (_isCapturing) return;

            int width = 0, height = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
            width = ScreenCapture_GetWidth();
            height = ScreenCapture_GetHeight();
#endif
            _waitingForCapture = false;
            if (width <= 0 || height <= 0)
            {
                FallbackToOff("invalid capture size");
                return;
            }

            _isCapturing = true;
            if (_captureTexture != null) Destroy(_captureTexture);
            _captureTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            _captureTexture.filterMode = FilterMode.Bilinear;

            // ブラウザ canvas 由来のピクセルは上下逆
            ShowTexture(_captureTexture, false, true);
            Debug.Log($"[DisplaySurface{displayIndex}] Screen capture started: {width}x{height}");
        }

        private void Update()
        {
            // モバイル: 背面カメラの検索結果を待つ
            if (_waitingForRearCamera)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                if (MobileCamera_IsReady() == 1)
                {
                    string label = MobileCamera_GetLabel();
                    Debug.Log($"[DisplaySurface{displayIndex}] Rear camera search complete: \"{label}\"");
                    StartRearCamera(label);
                    return;
                }
#endif
                _rearCameraTimeout -= Time.deltaTime;
                if (_rearCameraTimeout <= 0f)
                {
                    Debug.LogWarning($"[DisplaySurface{displayIndex}] Rear camera search timeout, using default");
                    StartRearCamera("");
                }
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            // SendMessage が届かなかった場合の保険: jslib 側の状態を見る
            if (_waitingForCapture && !_isCapturing)
            {
                if (ScreenCapture_IsCapturing() == 1 && ScreenCapture_GetWidth() > 0)
                {
                    InitializeCapture();
                }
                return;
            }

            if (_isCapturing && _captureTexture != null && ScreenCapture_UpdateBuffer() != 0)
            {
                IntPtr ptr = ScreenCapture_GetBufferPtr();
                int size = ScreenCapture_GetBufferSize();
                if (ptr != IntPtr.Zero && size > 0)
                {
                    _captureTexture.LoadRawTextureData(ptr, size);
                    _captureTexture.Apply();
                }
            }
#endif
        }

        // ─────────────────────────────────────
        // 表示
        // ─────────────────────────────────────

        private void ShowTexture(Texture texture, bool mirror, bool flipY)
        {
            if (_renderer == null) return;

            if (_material == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    Debug.LogError($"[DisplaySurface{displayIndex}] Shader 'Unlit/Texture' not found");
                    return;
                }
                _material = new Material(shader);
            }

            _material.mainTexture = texture;
            _material.mainTextureScale = new Vector2(mirror ? -1f : 1f, flipY ? -1f : 1f);
            _material.mainTextureOffset = new Vector2(mirror ? 1f : 0f, flipY ? 1f : 0f);
            _renderer.material = _material;
            _renderer.enabled = true;
        }

        /// <summary>
        /// LLM に渡す「見えている物」の説明を、映しているものに合わせる
        /// （何も映していない時は Renderer が消えて視界の一覧に出ない）
        /// </summary>
        private void UpdateDescriptor()
        {
            if (_descriptor == null) return;

            _descriptor.objectName = $"ディスプレイ{displayIndex}";
            switch (sourceMode)
            {
                case DisplaySourceMode.WebCam:
                    _descriptor.description = "ユーザーのWebカメラの映像";
                    break;
                case DisplaySourceMode.ScreenCapture:
                    _descriptor.description = _isMobileMode ? "ユーザーのスマホの背面カメラの映像" : "ユーザーが共有したPCの画面";
                    break;
                case DisplaySourceMode.UrlSnapshot:
                case DisplaySourceMode.UrlMjpeg:
                    _descriptor.description = "ネットワークカメラの映像";
                    break;
                default:
                    _descriptor.description = "何も映っていないディスプレイ";
                    break;
            }
        }

        // ─────────────────────────────────────
        // プレビュー（設定パネルのデバッグ表示用）
        // ─────────────────────────────────────

        /// <summary>今映しているテクスチャ（無ければ null）</summary>
        public Texture PreviewTexture
        {
            get
            {
                if (_urlSource != null && _urlSource.IsPlaying) return _urlSource.Texture;
                if (_isCapturing) return _captureTexture;
                if (_webCamTexture != null) return _webCamTexture;
                return null;
            }
        }

        /// <summary>プレビューで上下反転が必要か（画面共有 PC と WebGL の URL MJPEG は上下逆）</summary>
        public bool PreviewFlipY =>
            (_urlSource != null && _urlSource.IsPlaying) ? _urlSource.FlipY : _isCapturing;
    }
}
