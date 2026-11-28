namespace CyanNook.Core
{
    /// <summary>
    /// 複数クラスから参照されるPlayerPrefsキーの集約定義。
    /// 同じキー文字列を各クラスがローカルconstで二重定義すると、
    /// 片方だけリネームした際に静かに不整合になる（保存側と読込側が別キーになる）ため、
    /// 2箇所以上で使うキーは必ずここに定義して両側から参照する。
    /// 1クラスでしか使わないキーは従来どおり各クラスのローカルconstでよい。
    /// キーを追加・変更した場合はSettingsExporterのAllSettingsへの登録も確認すること。
    /// </summary>
    public static class SettingsKeys
    {
        /// <summary>Vision: キャラクターカメラのプレビュー常時レンダリング（LLMSettingsPanel / CharacterCameraController）</summary>
        public const string CameraPreview = "llm_cameraPreview";

        /// <summary>Vision: WebCam入力（LLMSettingsPanel / WebCamDisplayController）</summary>
        public const string WebCam = "llm_webCam";

        /// <summary>Vision: 画面キャプチャ（LLMSettingsPanel / ScreenCaptureDisplayController）</summary>
        public const string ScreenCapture = "llm_screenCapture";

        /// <summary>表示面の映像の取得元（DisplaySourceMode: 0=従来, 1=URL静止画, 2=URL MJPEG）・URL・静止画の取り直し間隔（秒）。
        /// WebCamDisplayController / ScreenCaptureDisplayController が保存・復元</summary>
        public const string WebCamSource = "llm_webCamSource";
        public const string WebCamUrl = "llm_webCamUrl";
        public const string WebCamUrlInterval = "llm_webCamUrlInterval";
        public const string ScreenCaptureSource = "llm_screenCaptureSource";
        public const string ScreenCaptureUrl = "llm_screenCaptureUrl";
        public const string ScreenCaptureUrlInterval = "llm_screenCaptureUrlInterval";

        /// <summary>IdleChat: 自律メッセージのプロンプト（LLMSettingsPanel / IdleChatController）</summary>
        public const string IdleChatMessage = "idleChat_message";

        /// <summary>Vision: 有効/無効（LLMSettingsPanelが保存 / ChatManagerが復元）</summary>
        public const string UseVision = "llm_useVision";

        /// <summary>会話履歴の最大保持数（LLMSettingsPanelが保存 / ChatManagerが復元）</summary>
        public const string MaxHistory = "llm_maxHistory";

        /// <summary>音声入力マイクON/OFF（VoiceSettingsPanelが保存 / VoiceInputControllerが復元）</summary>
        public const string MicEnabled = "voice_micEnabled";

        /// <summary>アバター: VRMファイル名（AvatarSettingsPanelが保存 / CharacterSetupが復元）</summary>
        public const string VrmFileName = "avatar_vrmFileName";

        /// <summary>アバター: キャラクター設定プロンプト（AvatarSettingsPanelが保存 / ChatManagerが復元）</summary>
        public const string CharacterPrompt = "avatar_characterPrompt";

        /// <summary>アバター: レスポンスフォーマットプロンプト（AvatarSettingsPanelが保存 / ChatManagerが復元）</summary>
        public const string ResponseFormat = "avatar_responseFormat";
    }
}
