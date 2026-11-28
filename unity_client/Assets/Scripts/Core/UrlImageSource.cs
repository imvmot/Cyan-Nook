using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Networking;

namespace CyanNook.Core
{
    /// <summary>
    /// 表示面（WebCam / 画面共有の Quad）に映す映像の取得元
    /// </summary>
    public enum DisplaySourceMode
    {
        /// <summary>従来どおり（WebCam / 画面共有・背面カメラ）</summary>
        Device = 0,
        /// <summary>URL の静止画を一定間隔で取り直す（Home Assistant の camera_proxy 等）</summary>
        UrlSnapshot = 1,
        /// <summary>URL の MJPEG ストリーム（静止画が連続で流れてくる形式）</summary>
        UrlMjpeg = 2,
    }

    /// <summary>
    /// URL の画像（静止画の定期取得 / MJPEG）を取得して Renderer に貼る。
    /// WebCamDisplayController / ScreenCaptureDisplayController が URL モードの時に使う。
    ///
    /// - 静止画: UnityWebRequest で取得 → Texture2D.LoadImage（エディタ / WebGL 共通）
    /// - MJPEG: WebGL はブラウザの img 要素で受けて canvas 経由でピクセルを渡す（UrlImage.jslib）。
    ///   エディタは受信データからJPEGの区切り（FFD8〜FFD9）を切り出して LoadImage
    ///
    /// ブラウザ（WebGL）では別サイトの画像は CORS の許可が無いと読めないため、
    /// 自前の nginx で中継して CORS ヘッダと認証を付ける運用を前提にする（examples/feed-server）。
    /// 取得した画像は LLM へ別送りしない（キャラクターカメラに映った時だけ見える）
    /// </summary>
    [DisallowMultipleComponent]
    public class UrlImageSource : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void UrlImage_Start(int id, string url, int maxWidth, int maxHeight);
        [DllImport("__Internal")] private static extern void UrlImage_Stop(int id);
        [DllImport("__Internal")] private static extern int UrlImage_UpdateBuffer(int id);
        [DllImport("__Internal")] private static extern int UrlImage_GetWidth(int id);
        [DllImport("__Internal")] private static extern int UrlImage_GetHeight(int id);
        [DllImport("__Internal")] private static extern IntPtr UrlImage_GetBufferPtr(int id);
        [DllImport("__Internal")] private static extern int UrlImage_GetBufferSize(int id);
#endif

        [Tooltip("MJPEG（WebGL）で Unity に渡す解像度の上限（縦横比を保って縮小）。" +
                 "大きいと毎回のピクセル転送が重くなるため画面共有と同じ程度にする")]
        public int maxWidth = 640;
        public int maxHeight = 480;

        [Tooltip("MJPEG のテクスチャ更新間隔（秒）")]
        public float mjpegFrameInterval = 0.1f;

        [Tooltip("静止画の取り直し間隔の下限（秒）")]
        public float minSnapshotInterval = 0.5f;

        [Tooltip("取得タイムアウト（秒）")]
        public int requestTimeout = 10;

        // jslib 側の状態を表示面ごとに分ける識別子
        private static int s_nextId = 1;
        private int _id;

        private Renderer _renderer;
        private Material _material;
        private Texture2D _texture;
        private bool _flipY;
        private bool _hasFrame;

        private bool _isPlaying;
        private DisplaySourceMode _mode;
        private string _url;
        private float _snapshotInterval;

        private Coroutine _snapshotLoop;
        private float _frameTimer;

        // 通信中の静止画リクエスト。StopCoroutine は using の後始末を走らせないため、
        // 止める時にこちらで中断・破棄する
        private UnityWebRequest _snapshotRequest;

        // エディタ用 MJPEG 受信
        private UnityWebRequest _mjpegRequest;
        private MjpegDownloadHandler _mjpegHandler;
        private float _mjpegReconnectTimer;

        // 失敗ログの連続出力を抑える（失敗 → 回復の切り替わりだけ出す）
        private bool _lastFailed;

        /// <summary>URL モードで動作中か（最初の画像が届く前も true）</summary>
        public bool IsPlaying => _isPlaying;

        /// <summary>表示中のテクスチャ（プレビュー用）。最初の画像が届くまでは null</summary>
        public Texture Texture => _hasFrame ? _texture : null;

        /// <summary>テクスチャが上下逆か（WebGL の MJPEG は canvas 由来で上下逆）</summary>
        public bool FlipY => _flipY;

        private void Awake()
        {
            _id = s_nextId++;
        }

        /// <summary>
        /// URL の映像の取得を始め、届いた画像を renderer に貼る
        /// </summary>
        public void Begin(string url, DisplaySourceMode mode, float snapshotIntervalSeconds, Renderer renderer)
        {
            End();

            if (string.IsNullOrWhiteSpace(url) || mode == DisplaySourceMode.Device)
            {
                Debug.LogWarning("[UrlImageSource] URL is empty, nothing to show");
                return;
            }

            _url = url.Trim();
            _mode = mode;
            _snapshotInterval = Mathf.Max(minSnapshotInterval, snapshotIntervalSeconds);
            _renderer = renderer;
            _isPlaying = true;
            _hasFrame = false;
            _lastFailed = false;
            _flipY = false;

            if (_texture == null)
            {
                _texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                _texture.filterMode = FilterMode.Bilinear;
                _texture.wrapMode = TextureWrapMode.Clamp;
            }

            if (mode == DisplaySourceMode.UrlSnapshot)
            {
                _snapshotLoop = StartCoroutine(SnapshotLoop());
            }
            else
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                _flipY = true;
                UrlImage_Start(_id, _url, maxWidth, maxHeight);
#else
                StartEditorMjpeg();
#endif
                _frameTimer = 0f;
            }

            Debug.Log($"[UrlImageSource] Begin: mode={mode}, interval={_snapshotInterval:F1}s");
        }

        /// <summary>
        /// 取得を止め、renderer を非表示にする
        /// </summary>
        public void End()
        {
            if (!_isPlaying) return;
            _isPlaying = false;

            if (_snapshotLoop != null)
            {
                StopCoroutine(_snapshotLoop);
                _snapshotLoop = null;
            }
            if (_snapshotRequest != null)
            {
                _snapshotRequest.Abort();
                _snapshotRequest.Dispose();
                _snapshotRequest = null;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            UrlImage_Stop(_id);
#else
            StopEditorMjpeg();
#endif

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }
            _hasFrame = false;

            Debug.Log("[UrlImageSource] End");
        }

        private void Update()
        {
            if (!_isPlaying || _mode != DisplaySourceMode.UrlMjpeg) return;

            _frameTimer -= Time.deltaTime;
            if (_frameTimer > 0f) return;
            _frameTimer = mjpegFrameInterval;

#if UNITY_WEBGL && !UNITY_EDITOR
            int result = UrlImage_UpdateBuffer(_id);
            if (result == 1)
            {
                int w = UrlImage_GetWidth(_id);
                int h = UrlImage_GetHeight(_id);
                // 直前に静止画（LoadImage で RGB24 等に変わる）を表示していた場合も形式を揃える
                if (_texture.width != w || _texture.height != h || _texture.format != TextureFormat.RGBA32)
                {
                    _texture.Reinitialize(w, h, TextureFormat.RGBA32, false);
                }
                _texture.LoadRawTextureData(UrlImage_GetBufferPtr(_id), UrlImage_GetBufferSize(_id));
                _texture.Apply();
                OnFrameLoaded();
            }
            else if (result < 0)
            {
                ReportFailure(result == -2
                    ? "cannot read pixels (CORS not allowed by the server?)"
                    : "failed to load stream");
            }
#else
            UpdateEditorMjpeg();
#endif
        }

        // ─────────────────────────────────────
        // 静止画
        // ─────────────────────────────────────

        private IEnumerator SnapshotLoop()
        {
            int counter = 0;
            while (_isPlaying)
            {
                char separator = _url.Contains("?") ? '&' : '?';
                string url = $"{_url}{separator}_cb={++counter}";

                // Cache-Control 等のリクエストヘッダは付けない（WebGL ではブラウザが CORS の事前確認
                // （OPTIONS）を送るようになり、GET だけを許可した中継に拒否されるため）。
                // キャッシュ避けは _cb クエリと中継側の Cache-Control: no-store で行う
                var request = UnityWebRequest.Get(url);
                _snapshotRequest = request;
                request.timeout = requestTimeout;

                yield return request.SendWebRequest();

                // End で中断・破棄された場合はここに戻らない（StopCoroutine 済み）
                _snapshotRequest = null;

                if (request.result == UnityWebRequest.Result.Success)
                {
                    if (_texture.LoadImage(request.downloadHandler.data, false))
                    {
                        OnFrameLoaded();
                    }
                    else
                    {
                        ReportFailure("response is not a JPEG/PNG image");
                    }
                }
                else
                {
                    ReportFailure(request.error);
                }
                request.Dispose();

                yield return new WaitForSeconds(_snapshotInterval);
            }
        }

        // ─────────────────────────────────────
        // 共通
        // ─────────────────────────────────────

        private void OnFrameLoaded()
        {
            if (_lastFailed)
            {
                Debug.Log("[UrlImageSource] Recovered");
                _lastFailed = false;
            }

            if (_hasFrame) return;
            _hasFrame = true;

            // 最初の画像が届いた時点で表示する（届く前の白や前回の映像を出さないため）
            if (_material == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    Debug.LogError("[UrlImageSource] Shader 'Unlit/Texture' not found");
                    return;
                }
                _material = new Material(shader);
            }

            _material.mainTexture = _texture;
            _material.mainTextureScale = _flipY ? new Vector2(1, -1) : Vector2.one;
            _material.mainTextureOffset = _flipY ? new Vector2(0, 1) : Vector2.zero;

            if (_renderer != null)
            {
                _renderer.material = _material;
                _renderer.enabled = true;
            }

            Debug.Log($"[UrlImageSource] First frame: {_texture.width}x{_texture.height}");
        }

        private void ReportFailure(string reason)
        {
            if (_lastFailed) return;
            _lastFailed = true;
            Debug.LogWarning($"[UrlImageSource] Failed to get image ({_mode}): {reason}");
        }

        // ─────────────────────────────────────
        // エディタ用 MJPEG
        // ─────────────────────────────────────

#if !(UNITY_WEBGL && !UNITY_EDITOR)
        private void StartEditorMjpeg()
        {
            _mjpegHandler = new MjpegDownloadHandler();
            _mjpegRequest = new UnityWebRequest(_url, UnityWebRequest.kHttpVerbGET, _mjpegHandler, null);
            _mjpegRequest.SendWebRequest();
            _mjpegReconnectTimer = 0f;
        }

        private void StopEditorMjpeg()
        {
            if (_mjpegRequest != null)
            {
                _mjpegRequest.Abort();
                _mjpegRequest.Dispose();
                _mjpegRequest = null;
            }
            _mjpegHandler = null;
        }

        private void UpdateEditorMjpeg()
        {
            if (_mjpegRequest == null) return;

            byte[] frame = _mjpegHandler.TakeLatestFrame();
            if (frame != null)
            {
                if (_texture.LoadImage(frame, false))
                {
                    OnFrameLoaded();
                }
            }

            // 切断されたら少し待って繋ぎ直す
            if (_mjpegRequest.isDone)
            {
                if (_mjpegRequest.result != UnityWebRequest.Result.Success)
                {
                    ReportFailure(_mjpegRequest.error);
                }

                _mjpegReconnectTimer += mjpegFrameInterval;
                if (_mjpegReconnectTimer >= 3f)
                {
                    StopEditorMjpeg();
                    StartEditorMjpeg();
                }
            }
        }

        /// <summary>
        /// MJPEG（multipart の JPEG 連続）の受信データから JPEG を1枚ずつ切り出し、最新の1枚だけ保持する
        /// </summary>
        private class MjpegDownloadHandler : DownloadHandlerScript
        {
            // 受信途中のデータ。区切りが見つからないまま膨らみ続けないよう上限を設ける
            private const int MaxBufferSize = 8 * 1024 * 1024;
            private readonly System.IO.MemoryStream _buffer = new System.IO.MemoryStream();
            private byte[] _latestFrame;
            private readonly object _lock = new object();

            public MjpegDownloadHandler() : base(new byte[64 * 1024]) { }

            public byte[] TakeLatestFrame()
            {
                lock (_lock)
                {
                    var frame = _latestFrame;
                    _latestFrame = null;
                    return frame;
                }
            }

            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                if (data == null || dataLength <= 0) return true;

                _buffer.Write(data, 0, dataLength);
                ExtractFrames();

                if (_buffer.Length > MaxBufferSize)
                {
                    _buffer.SetLength(0);
                }
                return true;
            }

            private void ExtractFrames()
            {
                byte[] buf = _buffer.GetBuffer();
                int len = (int)_buffer.Length;
                int consumed = 0;

                while (true)
                {
                    int soi = IndexOf(buf, len, consumed, 0xD8);
                    if (soi < 0)
                    {
                        // JPEG の始まりが無い部分（multipart の区切り行等）は捨てる。
                        // 末尾1バイトは次の受信と合わせて 0xFF 0xD8 になり得るので残す
                        consumed = Mathf.Max(consumed, len - 1);
                        break;
                    }
                    int eoi = IndexOf(buf, len, soi + 2, 0xD9);
                    if (eoi < 0)
                    {
                        consumed = soi; // 先頭の不要部分だけ捨て、続きを待つ
                        break;
                    }

                    int frameLength = eoi + 2 - soi;
                    var frame = new byte[frameLength];
                    Buffer.BlockCopy(buf, soi, frame, 0, frameLength);
                    lock (_lock)
                    {
                        _latestFrame = frame;
                    }
                    consumed = eoi + 2;
                }

                if (consumed > 0)
                {
                    int remain = len - consumed;
                    if (remain > 0)
                    {
                        Buffer.BlockCopy(buf, consumed, buf, 0, remain);
                    }
                    _buffer.SetLength(remain);
                    _buffer.Position = remain;
                }
            }

            // 0xFF に続く marker を探す（圧縮データ中の 0xFF は 0xFF00 に置き換えられているため誤検出しない。
            // ただし EXIF にサムネイル画像を埋め込んだ JPEG はサムネイル側の終端で切れる。エディタ専用のため許容）
            private static int IndexOf(byte[] buf, int len, int start, byte marker)
            {
                for (int i = Mathf.Max(0, start); i < len - 1; i++)
                {
                    if (buf[i] == 0xFF && buf[i + 1] == marker) return i;
                }
                return -1;
            }
        }
#endif

        private void OnDestroy()
        {
            End();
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
