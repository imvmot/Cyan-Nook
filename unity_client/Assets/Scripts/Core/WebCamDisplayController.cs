using UnityEngine;

namespace CyanNook.Core
{
    /// <summary>
    /// ユーザーのWebカメラ映像を取得し、シーン内のQuad（MeshRenderer）に表示する
    /// キャラクターカメラがこのQuadを含むシーンをレンダリングすることで、
    /// LLMがユーザーの姿を認識できるようになる
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class WebCamDisplayController : MonoBehaviour
    {
        // PlayerPrefsキー
        private const string PrefKey_WebCamEnabled = SettingsKeys.WebCam;

        [Header("WebCam Settings")]
        [Tooltip("使用するWebカメラデバイス名（空欄=デフォルトカメラ）")]
        public string deviceName = "";

        [Tooltip("要求解像度（幅）")]
        public int requestedWidth = 640;

        [Tooltip("要求解像度（高さ）")]
        public int requestedHeight = 480;

        [Tooltip("要求フレームレート")]
        public int requestedFPS = 30;

        [Header("Source")]
        [Tooltip("映像の取得元（Device=Webカメラ / URL静止画 / URL MJPEG）")]
        public DisplaySourceMode sourceMode = DisplaySourceMode.Device;

        [Tooltip("URL モードの映像の URL（CORS と認証は自前の中継側で付ける前提）")]
        public string sourceUrl = "";

        [Tooltip("URL 静止画の取り直し間隔（秒）")]
        public float urlSnapshotInterval = 2f;

        [Header("Display Settings")]
        [Tooltip("映像を水平反転する（フロントカメラ用）")]
        public bool mirrorHorizontal = true;

        [Tooltip("起動時に自動再生")]
        public bool autoPlay = true;

        private WebCamTexture _webCamTexture;
        private Renderer _renderer;
        private Material _material;
        private UrlImageSource _urlSource;

        /// <summary>
        /// 表示中かどうか（Webカメラ再生中 or URL の映像を取得中）
        /// </summary>
        public bool IsPlaying =>
            (_webCamTexture != null && _webCamTexture.isPlaying) ||
            (_urlSource != null && _urlSource.IsPlaying);

        // 表示したい状態か（StartWebCam〜StopWebCam の間）。URL が未入力で何も映っていない時も true のまま持ち、
        // 後から URL が入力されたら表示を始める（IsPlaying では判断できないため）
        private bool _wantPlaying;

        private void Awake()
        {
            // 設定の復元と部品の取得は Awake で済ませる（設定パネルの Start が先に走っても
            // 保存済みの取得元・URL が見えるように。StartWebCam が Start より先に呼ばれても動くように）
            _renderer = GetComponent<Renderer>();
            // ?? は UnityEngine.Object の null 判定（エディタの疑似null）を素通りするため明示的に判定する
            _urlSource = GetComponent<UrlImageSource>();
            if (_urlSource == null) _urlSource = gameObject.AddComponent<UrlImageSource>();

            // PlayerPrefsから設定を読み込み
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
                StartWebCam();
            }
            else
            {
                // 自動再生しない場合はRendererを無効化（何も表示しない）
                if (_renderer != null)
                {
                    _renderer.enabled = false;
                }
            }
        }

        /// <summary>
        /// PlayerPrefsから設定を読み込み
        /// </summary>
        private void LoadSettings()
        {
            if (PlayerPrefs.HasKey(PrefKey_WebCamEnabled))
            {
                autoPlay = PlayerPrefs.GetInt(PrefKey_WebCamEnabled) == 1;
                Debug.Log($"[WebCamDisplayController] Loaded saved webCam: {autoPlay}");
            }
            if (PlayerPrefs.HasKey(SettingsKeys.WebCamSource))
                sourceMode = (DisplaySourceMode)Mathf.Clamp(PlayerPrefs.GetInt(SettingsKeys.WebCamSource), 0, 2);
            if (PlayerPrefs.HasKey(SettingsKeys.WebCamUrl))
                sourceUrl = PlayerPrefs.GetString(SettingsKeys.WebCamUrl);
            if (PlayerPrefs.HasKey(SettingsKeys.WebCamUrlInterval))
                urlSnapshotInterval = PlayerPrefs.GetFloat(SettingsKeys.WebCamUrlInterval);
        }

        /// <summary>
        /// 映像の取得元を設定して保存する。表示中なら新しい取得元で表示し直す
        /// </summary>
        public void SetSource(DisplaySourceMode mode, string url, float snapshotInterval)
        {
            url = url != null ? url.Trim() : "";
            snapshotInterval = Mathf.Max(0.5f, snapshotInterval);

            // 変化が無ければ何もしない（入力欄のフォーカスが外れただけでも呼ばれるため、表示し直しのちらつきを防ぐ）
            bool modeChanged = mode != sourceMode;
            bool urlChanged = url != sourceUrl || !Mathf.Approximately(snapshotInterval, urlSnapshotInterval);
            if (!modeChanged && !urlChanged) return;

            sourceMode = mode;
            sourceUrl = url;
            urlSnapshotInterval = snapshotInterval;

            PlayerPrefs.SetInt(SettingsKeys.WebCamSource, (int)sourceMode);
            PlayerPrefs.SetString(SettingsKeys.WebCamUrl, sourceUrl);
            PlayerPrefs.SetFloat(SettingsKeys.WebCamUrlInterval, urlSnapshotInterval);
            PlayerPrefs.Save();

            // 表示したい状態なら新しい取得元で表示し直す。
            // Webカメラのまま URL・間隔だけ変わった場合は表示に関係ないので触らない
            bool affectsDisplay = modeChanged || sourceMode != DisplaySourceMode.Device;
            if (_wantPlaying && affectsDisplay)
            {
                StopWebCam();
                StartWebCam();
            }
        }

        /// <summary>
        /// Webカメラを起動してQuadに表示開始
        /// </summary>
        public void StartWebCam()
        {
#if UNITYROOM_BUILD
            // unityroom版（体験版）ではWebカメラ機能を封鎖。
            // UIを隠すだけではautoPlay既定値・PlayerPrefs復元・Importで
            // 起動し得るため、起動メソッド自体で塞ぐ
            Debug.LogWarning("[WebCamDisplayController] WebCam is disabled in unityroom build");
            return;
#else
            _wantPlaying = true;

            if (IsPlaying)
            {
                Debug.Log("[WebCamDisplayController] WebCam already playing");
                return;
            }

            // URL モード: Webカメラの代わりに URL の映像を表示（LLMへの別送りはしない）
            if (sourceMode != DisplaySourceMode.Device)
            {
                _urlSource.Begin(sourceUrl, sourceMode, urlSnapshotInterval, _renderer);
                return;
            }

            // WebCamTexture作成
            if (string.IsNullOrEmpty(deviceName))
            {
                _webCamTexture = new WebCamTexture(requestedWidth, requestedHeight, requestedFPS);
            }
            else
            {
                _webCamTexture = new WebCamTexture(deviceName, requestedWidth, requestedHeight, requestedFPS);
            }

            _webCamTexture.Play();

            // Unlitマテリアルを作成してテクスチャを設定
            SetupMaterial();

            Debug.Log($"[WebCamDisplayController] WebCam started: device=\"{_webCamTexture.deviceName}\", " +
                      $"requested={requestedWidth}x{requestedHeight}@{requestedFPS}fps");
#endif
        }

        /// <summary>
        /// Webカメラを停止
        /// </summary>
        public void StopWebCam()
        {
            _wantPlaying = false;

            if (_urlSource != null)
            {
                _urlSource.End();
            }

            if (_webCamTexture != null)
            {
                _webCamTexture.Stop();
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            Debug.Log("[WebCamDisplayController] WebCam stopped");
        }

        private void SetupMaterial()
        {
            if (_renderer == null) return;

            // Unlitマテリアルを作成（ライティングの影響を受けない）
            if (_material == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    Debug.LogError("[WebCamDisplayController] Shader 'Unlit/Texture' not found");
                    return;
                }
                _material = new Material(shader);
            }

            _material.mainTexture = _webCamTexture;

            // 水平反転（フロントカメラのミラー対応）
            if (mirrorHorizontal)
            {
                _material.mainTextureScale = new Vector2(-1, 1);
                _material.mainTextureOffset = new Vector2(1, 0);
            }
            else
            {
                _material.mainTextureScale = new Vector2(1, 1);
                _material.mainTextureOffset = new Vector2(0, 0);
            }

            _renderer.material = _material;
            _renderer.enabled = true;
        }

        private void OnDestroy()
        {
            if (_webCamTexture != null)
            {
                _webCamTexture.Stop();
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }

            if (_material != null)
            {
                Destroy(_material);
                _material = null;
            }
        }
    }
}
