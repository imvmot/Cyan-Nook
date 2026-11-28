using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CyanNook.Core
{
    /// <summary>
    /// ユーザーのデスクトップ/ウィンドウ画面をキャプチャし、シーン内のQuad（MeshRenderer）に表示する
    ///
    /// PC: ブラウザのScreen Capture API（getDisplayMedia）を使用
    /// モバイル: Screen Capture APIが非対応のため、背面カメラ（WebCamTexture）にフォールバック
    ///
    /// WebCamDisplayControllerと同様に、キャラクターカメラがこのQuadを含むシーンをレンダリングすることで
    /// LLMがユーザーの画面を認識できるようになる
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class ScreenCaptureDisplayController : MonoBehaviour
    {
        // PlayerPrefsキー
        private const string PrefKey_ScreenCaptureEnabled = SettingsKeys.ScreenCapture;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void ScreenCapture_Start(int maxWidth, int maxHeight, string callbackObjectName, string callbackMethodName);

        [DllImport("__Internal")]
        private static extern void ScreenCapture_Stop();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_IsCapturing();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_IsFrameReady();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_GetWidth();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_GetHeight();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_UpdateBuffer();

        [DllImport("__Internal")]
        private static extern System.IntPtr ScreenCapture_GetBufferPtr();

        [DllImport("__Internal")]
        private static extern int ScreenCapture_GetBufferSize();

        [DllImport("__Internal")]
        private static extern void MobileCamera_FindRearCamera();

        [DllImport("__Internal")]
        private static extern int MobileCamera_IsReady();

        [DllImport("__Internal")]
        private static extern string MobileCamera_GetLabel();
#endif

        [Header("Capture Settings")]
        [Tooltip("キャプチャ解像度の最大幅")]
        public int maxWidth = 640;

        [Tooltip("キャプチャ解像度の最大高さ")]
        public int maxHeight = 480;

        [Header("Display Settings")]
        [Tooltip("起動時に自動再生（前回の設定を復元）")]
        public bool autoPlay = false;

        [Header("Source")]
        [Tooltip("映像の取得元（Device=画面共有・モバイルは背面カメラ / URL静止画 / URL MJPEG）")]
        public DisplaySourceMode sourceMode = DisplaySourceMode.Device;

        [Tooltip("URL モードの映像の URL（CORS と認証は自前の中継側で付ける前提）")]
        public string sourceUrl = "";

        [Tooltip("URL 静止画の取り直し間隔（秒）")]
        public float urlSnapshotInterval = 2f;

        private UrlImageSource _urlSource;

        private Renderer _renderer;
        private Material _material;
        private Texture2D _texture;
        private bool _isCapturing;
        private bool _waitingForCapture;
        private int _captureWidth;
        private int _captureHeight;

        // モバイル背面カメラ用
        private WebCamTexture _webCamTexture;
        private bool _isMobileMode;
        private float _mobileCameraTimeout;
        private const float MOBILE_CAMERA_TIMEOUT_SEC = 5f;

        /// <summary>
        /// モバイルデバイスかどうか（Screen Capture API非対応 → 背面カメラにフォールバック）
        /// </summary>
        public bool IsMobileMode => _isMobileMode;

        /// <summary>
        /// 表示中かどうか（画面キャプチャ / モバイル背面カメラ / URL の映像）
        /// </summary>
        public bool IsPlaying => _isCapturing || (_urlSource != null && _urlSource.IsPlaying);

        /// <summary>URL の映像を表示中か</summary>
        public bool IsUrlSource => _urlSource != null && _urlSource.IsPlaying;

        private void Awake()
        {
            // 設定の復元と部品の取得は Awake で済ませる（設定パネルの Start が先に走っても
            // 保存済みの取得元・URL が見えるように。StartCapture が Start より先に呼ばれても動くように）
            _renderer = GetComponent<Renderer>();
            // ?? は UnityEngine.Object の null 判定（エディタの疑似null）を素通りするため明示的に判定する
            _urlSource = GetComponent<UrlImageSource>();
            if (_urlSource == null) _urlSource = gameObject.AddComponent<UrlImageSource>();
            _isMobileMode = Application.isMobilePlatform;

            if (_isMobileMode)
            {
                Debug.Log("[ScreenCaptureDisplayController] Mobile detected, using rear camera mode");
            }

            LoadSettings();
        }

        private void Start()
        {

#if UNITYROOM_BUILD
            // unityroom版では封鎖（Rendererも確実に無効化するため自動再生を止める）
            autoPlay = false;
#endif

            if (autoPlay)
            {
                StartCapture();
            }
            else
            {
                if (_renderer != null)
                {
                    _renderer.enabled = false;
                }
            }
        }

        private void LoadSettings()
        {
            if (PlayerPrefs.HasKey(PrefKey_ScreenCaptureEnabled))
            {
                autoPlay = PlayerPrefs.GetInt(PrefKey_ScreenCaptureEnabled) == 1;
                Debug.Log($"[ScreenCaptureDisplayController] Loaded saved screenCapture: {autoPlay}");
            }
            if (PlayerPrefs.HasKey(SettingsKeys.ScreenCaptureSource))
                sourceMode = (DisplaySourceMode)Mathf.Clamp(PlayerPrefs.GetInt(SettingsKeys.ScreenCaptureSource), 0, 2);
            if (PlayerPrefs.HasKey(SettingsKeys.ScreenCaptureUrl))
                sourceUrl = PlayerPrefs.GetString(SettingsKeys.ScreenCaptureUrl);
            if (PlayerPrefs.HasKey(SettingsKeys.ScreenCaptureUrlInterval))
                urlSnapshotInterval = PlayerPrefs.GetFloat(SettingsKeys.ScreenCaptureUrlInterval);
        }

        /// <summary>
        /// 映像の取得元を設定して保存する。表示中なら新しい取得元で表示し直す
        /// （画面共有に戻す場合はブラウザの共有ダイアログが要るため、表示し直さず停止だけする）
        /// </summary>
        public void SetSource(DisplaySourceMode mode, string url, float snapshotInterval)
        {
            url = url != null ? url.Trim() : "";
            snapshotInterval = Mathf.Max(0.5f, snapshotInterval);

            // 変化が無ければ何もしない（入力欄のフォーカスが外れただけでも呼ばれ、
            // 画面共有中に止めてしまうのを防ぐ）
            bool modeChanged = mode != sourceMode;
            bool urlChanged = url != sourceUrl || !Mathf.Approximately(snapshotInterval, urlSnapshotInterval);
            if (!modeChanged && !urlChanged) return;

            sourceMode = mode;
            sourceUrl = url;
            urlSnapshotInterval = snapshotInterval;

            PlayerPrefs.SetInt(SettingsKeys.ScreenCaptureSource, (int)sourceMode);
            PlayerPrefs.SetString(SettingsKeys.ScreenCaptureUrl, sourceUrl);
            PlayerPrefs.SetFloat(SettingsKeys.ScreenCaptureUrlInterval, urlSnapshotInterval);
            PlayerPrefs.Save();

            // 画面共有のまま URL・間隔だけ変わった場合は表示に関係ないので触らない
            if (!_wantPlaying) return;
            if (!modeChanged && sourceMode == DisplaySourceMode.Device) return;

            StopCapture();
            if (sourceMode != DisplaySourceMode.Device)
            {
                // URL の映像は共有ダイアログ不要なのでそのまま表示し直す
                StartCapture();
            }
            // 画面共有に戻した場合は共有ダイアログが要るため停止のまま（パネルがトグルを OFF に揃える）
        }

        // 表示したい状態か（StartCapture〜StopCapture の間）。URL が未入力で何も映っていない時も true のまま持ち、
        // 後から URL が入力されたら表示を始める（IsPlaying では判断できないため）
        private bool _wantPlaying;

        /// <summary>
        /// キャプチャを開始
        /// PC: ブラウザの画面共有ダイアログが表示される
        /// モバイル: 背面カメラを起動
        /// </summary>
        public void StartCapture()
        {
#if UNITYROOM_BUILD
            // unityroom版（体験版）では画面キャプチャ機能を封鎖。
            // UIを隠すだけではPlayerPrefs復元・Importで起動経路が残るため
            // 起動メソッド自体で塞ぐ
            Debug.LogWarning("[ScreenCaptureDisplayController] Screen capture is disabled in unityroom build");
#else
            _wantPlaying = true;

            if (IsPlaying || _waitingForCapture)
            {
                Debug.Log("[ScreenCaptureDisplayController] Already capturing");
                return;
            }

            // URL モード: 画面共有の代わりに URL の映像を表示（共有ダイアログ不要。LLMへの別送りはしない）
            if (sourceMode != DisplaySourceMode.Device)
            {
                _urlSource.Begin(sourceUrl, sourceMode, urlSnapshotInterval, _renderer);
                return;
            }

            if (_isMobileMode)
            {
                StartMobileCamera();
                return;
            }

            _waitingForCapture = true;

#if UNITY_WEBGL && !UNITY_EDITOR
            ScreenCapture_Start(maxWidth, maxHeight, gameObject.name, "OnScreenCaptureStartResult");
#else
            Debug.LogWarning("[ScreenCaptureDisplayController] Screen capture is only supported in WebGL builds");
#endif
#endif
        }

        /// <summary>
        /// キャプチャを停止
        /// </summary>
        public void StopCapture()
        {
            _wantPlaying = false;

            if (_urlSource != null && _urlSource.IsPlaying)
            {
                _urlSource.End();
                return;
            }

            if (_isMobileMode)
            {
                StopMobileCamera();
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            ScreenCapture_Stop();
#endif
            _isCapturing = false;
            _waitingForCapture = false;

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            Debug.Log("[ScreenCaptureDisplayController] Capture stopped");
        }

        /// <summary>
        /// jslib からのキャプチャ開始結果コールバック
        /// </summary>
        public void OnScreenCaptureStartResult(string result)
        {
            if (result == "ok")
            {
                InitializeCapture();
            }
            else
            {
                _waitingForCapture = false;
                _isCapturing = false;
                _wantPlaying = false; // 共有ダイアログのキャンセル等
                Debug.LogWarning($"[ScreenCaptureDisplayController] Capture failed: {result}");
            }
        }

        private void InitializeCapture()
        {
            if (_isCapturing) return;

#if UNITY_WEBGL && !UNITY_EDITOR
            _captureWidth = ScreenCapture_GetWidth();
            _captureHeight = ScreenCapture_GetHeight();
#endif
            _waitingForCapture = false;
            _isCapturing = true;
            SetupTexture();
            Debug.Log($"[ScreenCaptureDisplayController] Capture started: {_captureWidth}x{_captureHeight}");
        }

        /// <summary>
        /// ユーザーがブラウザ側で共有を停止した場合のコールバック
        /// </summary>
        public void OnScreenCaptureStopped(string unused)
        {
            // URL の映像を表示中は画面共有の停止通知を無視する（Renderer を消さない）
            if (IsUrlSource) return;

            _wantPlaying = false;
            _isCapturing = false;
            _waitingForCapture = false;

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            Debug.Log("[ScreenCaptureDisplayController] Capture stopped by user (browser)");
        }

        private void Update()
        {
            // モバイルカメラ: jslibのenumerateDevices結果をポーリング
            if (_isMobileMode && _waitingForCapture)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                if (MobileCamera_IsReady() == 1)
                {
                    string label = MobileCamera_GetLabel();
                    Debug.Log($"[ScreenCaptureDisplayController] Rear camera search complete: \"{label}\"");
                    StartMobileCameraWithDevice(label);
                    return;
                }
#endif
                _mobileCameraTimeout -= Time.deltaTime;
                if (_mobileCameraTimeout <= 0f)
                {
                    Debug.LogWarning("[ScreenCaptureDisplayController] Mobile camera search timeout, using default");
                    StartMobileCameraWithDevice("");
                }
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            // SendMessageが届かなかった場合のフォールバック：jslib側の状態をポーリング
            if (_waitingForCapture && !_isCapturing)
            {
                if (ScreenCapture_IsCapturing() == 1 && ScreenCapture_GetWidth() > 0)
                {
                    Debug.Log("[ScreenCaptureDisplayController] Detected capture via polling (SendMessage fallback)");
                    InitializeCapture();
                }
                return;
            }
#endif

            if (!_isCapturing || _texture == null) return;

#if UNITY_WEBGL && !UNITY_EDITOR
            // jslib内部バッファにフレームデータを書き込み
            if (ScreenCapture_UpdateBuffer() == 0) return;

            // jslib内部バッファのポインタをそのままTexture2Dに渡す
            System.IntPtr bufferPtr = ScreenCapture_GetBufferPtr();
            int bufferSize = ScreenCapture_GetBufferSize();
            if (bufferPtr != System.IntPtr.Zero && bufferSize > 0)
            {
                _texture.LoadRawTextureData(bufferPtr, bufferSize);
                _texture.Apply();
            }
#endif
        }

        private void SetupTexture()
        {
            if (_captureWidth <= 0 || _captureHeight <= 0) return;

            // テクスチャ作成（RGBA32）
            if (_texture != null)
            {
                Destroy(_texture);
            }
            _texture = new Texture2D(_captureWidth, _captureHeight, TextureFormat.RGBA32, false);
            _texture.filterMode = FilterMode.Bilinear;

            // Unlitマテリアルを作成
            if (_material == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    Debug.LogError("[ScreenCaptureDisplayController] Shader 'Unlit/Texture' not found");
                    return;
                }
                _material = new Material(shader);
            }

            _material.mainTexture = _texture;

            // 画面キャプチャはCanvasのY軸が反転しているため上下反転
            _material.mainTextureScale = new Vector2(1, -1);
            _material.mainTextureOffset = new Vector2(0, 1);

            if (_renderer != null)
            {
                _renderer.material = _material;
                _renderer.enabled = true;
            }
        }

        /// <summary>
        /// 現在のキャプチャテクスチャを取得（UIプレビュー用）
        /// モバイルモードではWebCamTextureを直接返す（自動更新されるためリアルタイムプレビュー可能）
        /// PC: Texture2D（Update()で毎フレーム更新）
        /// </summary>
        public Texture GetPreviewTexture()
        {
            if (IsUrlSource)
                return _urlSource.Texture;
            if (_isMobileMode)
                return _webCamTexture;
            return _texture;
        }

        /// <summary>
        /// プレビュー（RawImage）で上下反転が必要か。
        /// 画面共有（ブラウザ canvas 由来）と WebGL の URL MJPEG は上下逆
        /// </summary>
        public bool PreviewFlipY => IsUrlSource ? _urlSource.FlipY : !_isMobileMode;

        // ─────────────────────────────────────
        // モバイル背面カメラ
        // ─────────────────────────────────────

        private void StartMobileCamera()
        {
            _waitingForCapture = true;
            _mobileCameraTimeout = MOBILE_CAMERA_TIMEOUT_SEC;

#if UNITY_WEBGL && !UNITY_EDITOR
            // jslib経由でenumerateDevices()を使って背面カメラを検索（結果はポーリング取得）
            MobileCamera_FindRearCamera();
#else
            // エディタではisFrontFacingベースのフォールバック
            StartMobileCameraWithDevice(FindRearCameraDeviceFallback() ?? "");
#endif
        }

        /// <summary>
        /// 背面カメラデバイスラベルでWebCamTextureを起動する
        /// </summary>
        private void StartMobileCameraWithDevice(string deviceLabel)
        {
            _waitingForCapture = false;

            if (string.IsNullOrEmpty(deviceLabel))
            {
                // 背面カメラが見つからない場合はデフォルトカメラを使用
                _webCamTexture = new WebCamTexture(maxWidth, maxHeight, 15);
                Debug.Log("[ScreenCaptureDisplayController] Rear camera not found, using default camera");
            }
            else
            {
                _webCamTexture = new WebCamTexture(deviceLabel, maxWidth, maxHeight, 15);
                Debug.Log($"[ScreenCaptureDisplayController] Using rear camera: {deviceLabel}");
            }

            _webCamTexture.Play();
            _isCapturing = true;

            SetupMobileCameraMaterial();

            Debug.Log($"[ScreenCaptureDisplayController] Mobile camera started: {_webCamTexture.deviceName}");
        }

        private void StopMobileCamera()
        {
            if (_webCamTexture != null)
            {
                _webCamTexture.Stop();
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }

            _isCapturing = false;

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            Debug.Log("[ScreenCaptureDisplayController] Mobile camera stopped");
        }

        /// <summary>
        /// isFrontFacingベースの背面カメラ検索（エディタ用フォールバック）
        /// iOS WebGLではisFrontFacingが信頼できないため、本番ではjslib経由で検索する
        /// </summary>
        private string FindRearCameraDeviceFallback()
        {
            foreach (var device in WebCamTexture.devices)
            {
                if (!device.isFrontFacing)
                {
                    return device.name;
                }
            }
            return null;
        }

        private void SetupMobileCameraMaterial()
        {
            if (_renderer == null || _webCamTexture == null) return;

            if (_material == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    Debug.LogError("[ScreenCaptureDisplayController] Shader 'Unlit/Texture' not found");
                    return;
                }
                _material = new Material(shader);
            }

            _material.mainTexture = _webCamTexture;
            // 背面カメラはミラー不要、Y軸反転もなし
            _material.mainTextureScale = new Vector2(1, 1);
            _material.mainTextureOffset = new Vector2(0, 0);

            _renderer.material = _material;
            _renderer.enabled = true;
        }

        // ─────────────────────────────────────

        private void OnDestroy()
        {
            // モバイルカメラのクリーンアップ
            if (_webCamTexture != null)
            {
                _webCamTexture.Stop();
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            if (_isCapturing && !_isMobileMode)
            {
                ScreenCapture_Stop();
            }
#endif

            if (_texture != null)
            {
                Destroy(_texture);
                _texture = null;
            }

            if (_material != null)
            {
                Destroy(_material);
                _material = null;
            }
        }
    }
}
