using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using CyanNook.Chat;
using CyanNook.Character;
using CyanNook.Core;

namespace CyanNook.UI
{
    /// <summary>
    /// LLM設定パネル
    /// API設定、Vision、IdleChat、WebCam設定を管理
    /// </summary>
    public class LLMSettingsPanel : MonoBehaviour
    {
        /// <summary>
        /// LLM設定が正常に保存されたときに発火（初回起動時のEntry開始トリガー用）
        /// </summary>
        public event Action OnLLMConfigured;

        // PlayerPrefsキー
        private const string PrefKey_UseVision = SettingsKeys.UseVision;
        private const string PrefKey_MaxHistory = SettingsKeys.MaxHistory;
        private const string PrefKey_CameraPreview = SettingsKeys.CameraPreview;
        private const string PrefKey_IdleChatMessage = SettingsKeys.IdleChatMessage;

        [Header("References")]
        public ChatManager chatManager;
        [Tooltip("ディスプレイ1（部屋の中の表示面）")]
        public DisplaySurfaceController display1;
        [Tooltip("ディスプレイ2（部屋の中の表示面）")]
        public DisplaySurfaceController display2;
        public IdleChatController idleChatController;
        public CronScheduler cronScheduler;
        public SleepController sleepController;
        public OutingController outingController;
        public FirstRunController firstRunController;
        public ExternalActionFeedController externalActionFeedController;

        [Header("UI - API Config")]
        [Tooltip("AI Service選択（Ollama, LM Studio, Dify, OpenAI）")]
        public TMP_Dropdown apiTypeDropdown;

        [Tooltip("エンドポイントURL入力")]
        public TMP_InputField endpointInputField;

        [Tooltip("APIキー入力（Dify/OpenAI用）")]
        public TMP_InputField apiKeyInputField;

        [Tooltip("モデル名入力")]
        public TMP_InputField modelNameInputField;

        [Header("UI - Generation Parameters")]
        [Tooltip("生成パラメータセクション（Dify時非表示）")]
        public GameObject generationParamsSection;

        [Tooltip("Temperature入力")]
        public TMP_InputField temperatureInputField;

        [Tooltip("Top P入力")]
        public TMP_InputField topPInputField;

        [Tooltip("Top K入力")]
        public TMP_InputField topKInputField;

        [Tooltip("最大応答トークン数入力")]
        public TMP_InputField numPredictInputField;

        [Tooltip("コンテキスト長入力")]
        public TMP_InputField numCtxInputField;

        [Tooltip("繰り返しペナルティ入力")]
        public TMP_InputField repeatPenaltyInputField;

        [Tooltip("Thinkingモードトグル")]
        public Toggle thinkToggle;

        [Header("UI - Conversation")]
        [Tooltip("会話履歴最大保持数")]
        public TMP_InputField maxHistoryInputField;

        [Header("UI - Vision")]
        [Tooltip("ビジョン機能ON/OFF")]
        public Toggle useVisionToggle;

        [Tooltip("カメラプレビュー表示用RawImage")]
        public RawImage cameraPreviewImage;

        [Tooltip("カメラプレビュー表示切替トグル")]
        public Toggle cameraPreviewToggle;

        [Header("UI - Periodic Execution（定期実行）")]
        [Tooltip("定期実行（IdleChat/SleepChat/Outing）マスターON/OFF")]
        public Toggle periodicToggle;

        [Tooltip("定期実行の詳細設定グループ（ON時のみ表示。IdleChat/Sleep/Outingセクションの親）")]
        public GameObject periodicDetailsGroup;

        [Header("UI - IdleChat")]
        [Tooltip("クールダウン秒数（0で個別無効）")]
        public TMP_InputField cooldownInputField;

        [Tooltip("自律リクエストメッセージ")]
        public TMP_InputField idleChatMessageInputField;

        [Header("UI - External Action Feed（外部アクションフィード）")]
        [Tooltip("外部アクションフィードON/OFF")]
        public Toggle feedToggle;

        [Tooltip("フィードの詳細設定グループ（ON時のみ表示）")]
        public GameObject feedDetailsGroup;

        [Tooltip("応答JSON購読URL")]
        public TMP_InputField feedActionUrlInputField;

        [Tooltip("購読間隔（秒、0で無効）")]
        public TMP_InputField feedIntervalInputField;

        [Tooltip("context JSON公開URL")]
        public TMP_InputField feedContextUrlInputField;

        [Tooltip("カメラ画像公開URL")]
        public TMP_InputField feedCameraUrlInputField;

        [Tooltip("公開間隔（秒、0で無効）")]
        public TMP_InputField feedPublishIntervalInputField;

        [Tooltip("フィード音声(voice.wav)再生トグル")]
        public Toggle feedVoiceToggle;

        [Tooltip("フィード音声(voice.wav)購読URL入力（空でアクションURLから自動導出）")]
        public TMP_InputField feedVoiceUrlInputField;

        [Tooltip("thinking状況読み上げトグル")]
        public Toggle feedThinkingVoiceToggle;

        [Tooltip("thinking状況読み上げのピッチ倍率入力（1.0=通常）")]
        public TMP_InputField feedThinkingPitchInputField;

        [Tooltip("解説ページを開くボタン")]
        public Button feedHelpButton;

        [Tooltip("解説ページのURL")]
        public string feedHelpUrl = "";

        [Header("UI - Cron Scheduler")]
        [Tooltip("CronスケジューラーON/OFF")]
        public Toggle cronSchedulerToggle;

        [Tooltip("Cronジョブ再読み込みボタン")]
        public Button cronReloadButton;

        [Tooltip("自動リロード間隔（分）。0=無効")]
        public TMP_InputField cronAutoReloadInputField;

        [Header("UI - Sleep")]
        // 睡眠時間 (Default/Min/Max) はキャラ性の設定として AvatarSettingsPanel に移動済み
        [Tooltip("夢メッセージ間隔（分）")]
        public TMP_InputField dreamIntervalInputField;

        [Tooltip("夢メッセージプロンプト")]
        public TMP_InputField dreamPromptInputField;

        [Tooltip("起床時システムメッセージ")]
        public TMP_InputField wakeUpMessageInputField;

        [Header("UI - Outing")]
        [Tooltip("外出中メッセージ間隔（分）")]
        public TMP_InputField outingIntervalInputField;

        [Tooltip("外出中プロンプトメッセージ")]
        public TMP_InputField outingPromptInputField;

        [Tooltip("入室時プロンプトメッセージ")]
        public TMP_InputField entryPromptInputField;

        [Header("UI - Display")]
        // ディスプレイ1/2 に映すもの（OFF / WebCam / 画面共有 / URL静止画 / URL MJPEG）。
        // WebCam と画面共有は2つのディスプレイで同時には選べない（後から選んだ方を拒否して警告を出す）
        [Tooltip("ディスプレイ1 に映すもの")]
        public TMP_Dropdown display1SourceDropdown;
        [Tooltip("ディスプレイ1 の URL")]
        public TMP_InputField display1UrlInputField;
        [Tooltip("ディスプレイ1 の静止画の取り直し間隔（秒）")]
        public TMP_InputField display1IntervalInputField;

        [Tooltip("ディスプレイ2 に映すもの")]
        public TMP_Dropdown display2SourceDropdown;
        [Tooltip("ディスプレイ2 の URL")]
        public TMP_InputField display2UrlInputField;
        [Tooltip("ディスプレイ2 の静止画の取り直し間隔（秒）")]
        public TMP_InputField display2IntervalInputField;

        [Tooltip("WebCam / 画面共有を2つのディスプレイで同時に選んだ時の警告（数秒で消える）")]
        public GameObject displayConflictWarning;

        [Tooltip("画面共有のプレビュー表示用RawImage（カメラプレビューON時のみ表示）")]
        public RawImage screenCapturePreviewImage;

        [Header("UI - Annotations")]
        [Tooltip("Dify選択時の注釈テキスト")]
        public TMP_Text difyAnnotationText;

        [Header("UI - Buttons")]
        [Tooltip("設定保存ボタン")]
        public Button saveButton;

        [Tooltip("接続テストボタン")]
        public Button testConnectionButton;

        [Header("UI - Advanced")]
        [Tooltip("追加リクエストパラメータ（JSONオブジェクト）。LM Studio/OpenAI選択時のみ表示される上級者設定。model/messages/streamを上書きすると壊れるため指定しないこと")]
        public TMP_InputField extraParamsInputField;

        [Header("UI - Status")]
        [Tooltip("ステータス表示")]
        public TMP_Text statusText;

        [Header("Unityroom Build")]
        [Tooltip("unityroom版（体験版）で非表示にするUI。外部アクションフィード/Cron/WebCam/画面キャプチャの各セクション（ラベル含む行の親）を割り当てる")]
        public GameObject[] hideOnUnityroomBuild;

        // 初期化フラグ（イベントハンドラの重複登録を防ぐ）
        private bool _isCameraPreviewInitialized = false;
        private Coroutine _cameraPreviewRetryCoroutine = null;

        // ドロップダウンindex ↔ LLMApiType の間接マッピング
        // UNITYROOM_BUILD では対応プロバイダのみ表示する
        private System.Collections.Generic.List<LLMApiType> _availableApiTypes;

        private void Awake()
        {
            // 利用可能プロバイダリストを構築
            _availableApiTypes = new System.Collections.Generic.List<LLMApiType>();
#if UNITYROOM_BUILD
            _availableApiTypes.Add(LLMApiType.Gemini);
            _availableApiTypes.Add(LLMApiType.WebLLM);
#else
            _availableApiTypes.Add(LLMApiType.Ollama);
            _availableApiTypes.Add(LLMApiType.LMStudio);
            _availableApiTypes.Add(LLMApiType.Dify);
            _availableApiTypes.Add(LLMApiType.OpenAI);
            _availableApiTypes.Add(LLMApiType.Claude);
            _availableApiTypes.Add(LLMApiType.Gemini);
            _availableApiTypes.Add(LLMApiType.WebLLM);
#endif

            // APIキー入力欄のマスク表示
            if (apiKeyInputField != null)
            {
                apiKeyInputField.contentType = TMP_InputField.ContentType.Password;
            }

            // ドロップダウンオプション初期化（OnEnable()のLoadConfigToUI()より先に実行する必要がある）
            if (apiTypeDropdown != null)
            {
                apiTypeDropdown.ClearOptions();
                var labels = new System.Collections.Generic.List<string>();
                foreach (var apiType in _availableApiTypes)
                {
                    labels.Add(GetApiTypeLabel(apiType));
                }
                apiTypeDropdown.AddOptions(labels);
            }

            // 保存済み設定の復元は各コントローラー側で行う
            // （Vision/MaxHistory=ChatManager.Awake、IdleChatメッセージ=IdleChatController、
            // カメラ系=各コントローラー。パネルの初期アクティブ状態に依存させないため）

#if UNITYROOM_BUILD
            // 体験版で封鎖する機能（外部フィード/Cron/WebCam/画面キャプチャ）のUIを非表示化。
            // 機能自体は各コントローラー側のUNITYROOM_BUILDガードで停止済み
            if (hideOnUnityroomBuild != null)
            {
                foreach (var go in hideOnUnityroomBuild)
                {
                    if (go != null) go.SetActive(false);
                }
            }
#endif
        }

        /// <summary>
        /// ドロップダウンindexから対応するLLMApiTypeを取得
        /// </summary>
        private LLMApiType GetApiTypeFromDropdownIndex(int index)
        {
            if (_availableApiTypes != null && index >= 0 && index < _availableApiTypes.Count)
                return _availableApiTypes[index];
            return LLMApiType.Gemini; // フォールバック
        }

        /// <summary>
        /// LLMApiTypeからドロップダウンindexを取得（見つからなければ0）
        /// </summary>
        private int GetDropdownIndexFromApiType(LLMApiType apiType)
        {
            if (_availableApiTypes != null)
            {
                int idx = _availableApiTypes.IndexOf(apiType);
                if (idx >= 0) return idx;
            }
            return 0;
        }

        /// <summary>
        /// LLMApiType → ドロップダウン表示ラベル
        /// </summary>
        private static string GetApiTypeLabel(LLMApiType apiType)
        {
            switch (apiType)
            {
                case LLMApiType.Ollama: return "Ollama";
                case LLMApiType.LMStudio: return "LM Studio (OpenAI-compatible)";
                case LLMApiType.Dify: return "Dify";
                case LLMApiType.OpenAI: return "OpenAI";
                case LLMApiType.Claude: return "Claude";
                case LLMApiType.Gemini: return "Gemini";
                case LLMApiType.WebLLM: return "WebLLM (Browser)";
                default: return apiType.ToString();
            }
        }

        private void OnEnable()
        {
            // パネルが表示されるたびに現在の設定を反映
            LoadConfigToUI();
            LoadPeriodicToUI();
            LoadIdleChatToUI();
            LoadCronSchedulerToUI();
            LoadSleepToUI();
            LoadOutingToUI();
            LoadFeedToUI();
            LoadVisionToUI();

            // カメラプレビューの初期化（パネル初回表示時にも実行）
            InitializeCameraPreview();
        }

        private void Start()
        {
            // APIタイプドロップダウンイベント登録
            if (apiTypeDropdown != null)
            {
                apiTypeDropdown.onValueChanged.AddListener(OnApiTypeChanged);
            }

            // 保存ボタン
            if (saveButton != null)
            {
                saveButton.onClick.AddListener(OnSaveClicked);
            }

            // 接続テストボタン
            if (testConnectionButton != null)
            {
                testConnectionButton.onClick.AddListener(OnTestConnectionClicked);
            }

            // カメラプレビュー（OnEnable()で初期化されるためStart()では不要）

            // ディスプレイ1/2
            InitializeDisplayUI();

            // 定期実行マスター
            InitializePeriodicSettings();

            // IdleChat
            InitializeIdleChatSettings();

            // Cron Scheduler
            InitializeCronSchedulerToggle();

            // 外部アクションフィード
            InitializeFeedSettings();

            // Sleep
            InitializeSleepSettings();

            // Outing
            InitializeOutingSettings();

            // Vision
            InitializeVisionToggle();

            // MaxHistory
            if (maxHistoryInputField != null)
            {
                maxHistoryInputField.onEndEdit.AddListener(OnMaxHistoryChanged);
            }

            // IdleChatメッセージ
            if (idleChatMessageInputField != null)
            {
                idleChatMessageInputField.onEndEdit.AddListener(OnIdleChatMessageChanged);
            }

            // 全Awake()完了後にUIを再反映（LLMClient.Awake()の実行順に依存しないようにする）
            LoadConfigToUI();
        }

        private void OnDisable()
        {
            CleanupDisplayCoroutines();
        }

        private void OnDestroy()
        {
            // コルーチンをキャンセル
            if (_cameraPreviewRetryCoroutine != null)
            {
                StopCoroutine(_cameraPreviewRetryCoroutine);
                _cameraPreviewRetryCoroutine = null;
            }

            if (apiTypeDropdown != null)
                apiTypeDropdown.onValueChanged.RemoveListener(OnApiTypeChanged);
            if (cameraPreviewToggle != null)
                cameraPreviewToggle.onValueChanged.RemoveListener(OnCameraPreviewToggleChanged);
            if (display1SourceDropdown != null)
                display1SourceDropdown.onValueChanged.RemoveListener(OnDisplay1SourceChanged);
            if (display1UrlInputField != null)
                display1UrlInputField.onEndEdit.RemoveListener(OnDisplay1TextChanged);
            if (display1IntervalInputField != null)
                display1IntervalInputField.onEndEdit.RemoveListener(OnDisplay1TextChanged);
            if (display2SourceDropdown != null)
                display2SourceDropdown.onValueChanged.RemoveListener(OnDisplay2SourceChanged);
            if (display2UrlInputField != null)
                display2UrlInputField.onEndEdit.RemoveListener(OnDisplay2TextChanged);
            if (display2IntervalInputField != null)
                display2IntervalInputField.onEndEdit.RemoveListener(OnDisplay2TextChanged);
            if (display1 != null)
                display1.OnSourceModeChanged -= OnDisplay1ModeChangedInternally;
            if (display2 != null)
                display2.OnSourceModeChanged -= OnDisplay2ModeChangedInternally;
            if (periodicToggle != null)
                periodicToggle.onValueChanged.RemoveListener(OnPeriodicToggleChanged);
            if (feedToggle != null)
                feedToggle.onValueChanged.RemoveListener(OnFeedToggleChanged);
            if (feedActionUrlInputField != null)
                feedActionUrlInputField.onEndEdit.RemoveListener(OnFeedActionUrlChanged);
            if (feedIntervalInputField != null)
                feedIntervalInputField.onEndEdit.RemoveListener(OnFeedIntervalChanged);
            if (feedContextUrlInputField != null)
                feedContextUrlInputField.onEndEdit.RemoveListener(OnFeedContextUrlChanged);
            if (feedCameraUrlInputField != null)
                feedCameraUrlInputField.onEndEdit.RemoveListener(OnFeedCameraUrlChanged);
            if (feedPublishIntervalInputField != null)
                feedPublishIntervalInputField.onEndEdit.RemoveListener(OnFeedPublishIntervalChanged);
            if (feedVoiceToggle != null)
                feedVoiceToggle.onValueChanged.RemoveListener(OnFeedVoiceToggleChanged);
            if (feedVoiceUrlInputField != null)
                feedVoiceUrlInputField.onEndEdit.RemoveListener(OnFeedVoiceUrlChanged);
            if (feedThinkingVoiceToggle != null)
                feedThinkingVoiceToggle.onValueChanged.RemoveListener(OnFeedThinkingVoiceToggleChanged);
            if (feedThinkingPitchInputField != null)
                feedThinkingPitchInputField.onEndEdit.RemoveListener(OnFeedThinkingPitchChanged);
            if (feedHelpButton != null)
                feedHelpButton.onClick.RemoveListener(OnFeedHelpClicked);
            if (cronSchedulerToggle != null)
                cronSchedulerToggle.onValueChanged.RemoveListener(OnCronSchedulerToggleChanged);
            if (cronReloadButton != null)
                cronReloadButton.onClick.RemoveListener(OnCronReloadClicked);
            if (cronAutoReloadInputField != null)
                cronAutoReloadInputField.onEndEdit.RemoveListener(OnCronAutoReloadChanged);
            if (cooldownInputField != null)
                cooldownInputField.onEndEdit.RemoveListener(OnCooldownChanged);
            if (useVisionToggle != null)
                useVisionToggle.onValueChanged.RemoveListener(OnVisionToggleChanged);
            if (maxHistoryInputField != null)
                maxHistoryInputField.onEndEdit.RemoveListener(OnMaxHistoryChanged);
            if (idleChatMessageInputField != null)
                idleChatMessageInputField.onEndEdit.RemoveListener(OnIdleChatMessageChanged);
            if (dreamIntervalInputField != null)
                dreamIntervalInputField.onEndEdit.RemoveListener(OnDreamIntervalChanged);
            if (dreamPromptInputField != null)
                dreamPromptInputField.onEndEdit.RemoveListener(OnDreamPromptChanged);
            if (wakeUpMessageInputField != null)
                wakeUpMessageInputField.onEndEdit.RemoveListener(OnWakeUpMessageChanged);
            if (outingIntervalInputField != null)
                outingIntervalInputField.onEndEdit.RemoveListener(OnOutingIntervalChanged);
            if (outingPromptInputField != null)
                outingPromptInputField.onEndEdit.RemoveListener(OnOutingPromptChanged);
            if (entryPromptInputField != null)
                entryPromptInputField.onEndEdit.RemoveListener(OnEntryPromptChanged);
        }

        // ─────────────────────────────────────
        // API設定
        // ─────────────────────────────────────

        private void LoadConfigToUI()
        {
            var llmClient = chatManager?.llmClient;
            if (llmClient == null) return;

            var config = llmClient.CurrentConfig ?? LLMConfig.GetDefault();

            if (apiTypeDropdown != null)
                apiTypeDropdown.value = GetDropdownIndexFromApiType(config.apiType);
            if (endpointInputField != null)
                endpointInputField.text = config.apiEndpoint;
            if (modelNameInputField != null)
                modelNameInputField.text = config.modelName;
            if (apiKeyInputField != null)
                apiKeyInputField.text = config.apiKey ?? "";
            if (extraParamsInputField != null)
                extraParamsInputField.text = config.extraParamsJson ?? "";

            // 生成パラメータ
            if (temperatureInputField != null)
                temperatureInputField.text = config.temperature.ToString("F2");
            if (topPInputField != null)
                topPInputField.text = config.topP.ToString("F2");
            if (topKInputField != null)
                topKInputField.text = config.topK.ToString();
            if (numPredictInputField != null)
                numPredictInputField.text = config.numPredict.ToString();
            if (numCtxInputField != null)
                numCtxInputField.text = config.numCtx.ToString();
            if (repeatPenaltyInputField != null)
                repeatPenaltyInputField.text = config.repeatPenalty.ToString("F1");
            if (thinkToggle != null)
                thinkToggle.isOn = config.think;

            UpdateApiKeyVisibility(config.apiType);
            SetStatus("");
        }

        private void OnApiTypeChanged(int index)
        {
            // indexの直接キャストは不可（UNITYROOM_BUILDではドロップダウンの選択肢が
            // [Gemini, WebLLM] のみで、enum値とindexがずれる）
            var newApiType = GetApiTypeFromDropdownIndex(index);
            UpdateApiKeyVisibility(newApiType);

            // エンドポイントが別のAPIタイプのデフォルト値の場合、新しいデフォルトに自動切替
            if (endpointInputField != null)
            {
                string currentEndpoint = endpointInputField.text.Trim();
                bool isKnownDefault = false;

                // 現在の値が既知のデフォルトエンドポイントか確認
                foreach (LLMApiType type in Enum.GetValues(typeof(LLMApiType)))
                {
                    if (type != newApiType && currentEndpoint == LLMConfig.GetDefaultEndpoint(type))
                    {
                        isKnownDefault = true;
                        break;
                    }
                }

                // 空欄 or 別APIタイプのデフォルト → 新しいデフォルトに切替
                if (string.IsNullOrEmpty(currentEndpoint) || isKnownDefault)
                {
                    endpointInputField.text = LLMConfig.GetDefaultEndpoint(newApiType);
                }
            }
        }

        private void UpdateApiKeyVisibility(LLMApiType apiType)
        {
            bool isWebLLM = apiType == LLMApiType.WebLLM;
            bool isDify = apiType == LLMApiType.Dify;

            if (apiKeyInputField != null)
            {
#if UNITYROOM_BUILD
                // unityroom版（体験版）ではユーザー自身のキー入力を禁止
                // （Geminiは内蔵キー固定。IndexedDB平文保存リスクの回避）
                bool needsApiKey = false;
#else
                bool needsApiKey = apiType == LLMApiType.Dify || apiType == LLMApiType.OpenAI || apiType == LLMApiType.Claude || apiType == LLMApiType.Gemini;
#endif
                apiKeyInputField.gameObject.SetActive(needsApiKey);
            }

            // Dify注釈
            if (difyAnnotationText != null)
            {
                difyAnnotationText.gameObject.SetActive(isDify);
            }

            // WebLLM/Dify選択時はモデル名を非表示
            if (modelNameInputField != null)
            {
#if UNITYROOM_BUILD
                // unityroom版では内蔵キーで高コストモデルを指定されないようモデル名も固定
                modelNameInputField.gameObject.SetActive(false);
#else
                modelNameInputField.gameObject.SetActive(!isDify && !isWebLLM);
#endif
            }

            // Dify選択時は生成パラメータセクションを非表示（WebLLMは表示する）
            if (generationParamsSection != null)
            {
                generationParamsSection.SetActive(!isDify);
            }

            // WebLLM選択時はエンドポイントを非表示
            if (endpointInputField != null)
            {
#if UNITYROOM_BUILD
                // unityroom版では会話内容を任意サーバーへ送らせないようエンドポイントも固定
                endpointInputField.gameObject.SetActive(false);
#else
                endpointInputField.gameObject.SetActive(!isWebLLM);
#endif
            }

            // 追加パラメータはOpenAI互換プロバイダー（LM Studio/OpenAI）のみ表示
            // （unityroom版は選択肢にこの2つが無いため常に非表示になる）
            if (extraParamsInputField != null)
            {
                bool supportsExtraParams = apiType == LLMApiType.LMStudio || apiType == LLMApiType.OpenAI;
                extraParamsInputField.gameObject.SetActive(supportsExtraParams);
            }

            // thinkフィールドを送信するのはOllamaのみのため、他プロバイダーでは行ごと非表示
            // （OpenAI互換でのthinking制御はExtra Paramsで行う。
            // ラベルを含む行コンテナ=トグルの親を非表示にする）
            if (thinkToggle != null)
            {
                thinkToggle.transform.parent.gameObject.SetActive(apiType == LLMApiType.Ollama);
            }
        }

        private void OnSaveClicked()
        {
            var llmClient = chatManager?.llmClient;
            if (llmClient == null)
            {
                SetStatus("Error: LLMClient not found");
                return;
            }

            var selectedApiType = apiTypeDropdown != null
                ? GetApiTypeFromDropdownIndex(apiTypeDropdown.value) : LLMApiType.Gemini;

            // 追加パラメータの検証（対象プロバイダー選択時のみ。
            // 対象外プロバイダーでは欄が非表示のため、残存する古い値で保存を妨げない。
            // 不正なJSONは送信時に黙って捨てられるので、保存前に検知してユーザーに知らせる）
            string extraParams = extraParamsInputField != null ? extraParamsInputField.text : "";
            bool extraParamsApply = selectedApiType == LLMApiType.LMStudio || selectedApiType == LLMApiType.OpenAI;
            if (extraParamsApply && !string.IsNullOrWhiteSpace(extraParams) &&
                !LLMConfig.TryGetExtraParamsBody(extraParams, out _))
            {
                SetStatus("Error: Extra Params must be a valid JSON object like {\"key\":value}");
                return;
            }

            // LLM API設定
            var defaults = LLMConfig.GetDefault();
            var config = new LLMConfig
            {
                apiType = selectedApiType,
                apiEndpoint = endpointInputField != null ? endpointInputField.text : "",
                modelName = modelNameInputField != null ? modelNameInputField.text : "",
                apiKey = apiKeyInputField != null ? apiKeyInputField.text : "",
                extraParamsJson = extraParams,
                temperature = ParseFloat(temperatureInputField, llmClient.CurrentConfig?.temperature ?? defaults.temperature),
                topP = ParseFloat(topPInputField, llmClient.CurrentConfig?.topP ?? defaults.topP),
                topK = ParseInt(topKInputField, llmClient.CurrentConfig?.topK ?? defaults.topK),
                numPredict = ParseInt(numPredictInputField, llmClient.CurrentConfig?.numPredict ?? defaults.numPredict),
                numCtx = ParseInt(numCtxInputField, llmClient.CurrentConfig?.numCtx ?? defaults.numCtx),
                repeatPenalty = ParseFloat(repeatPenaltyInputField, llmClient.CurrentConfig?.repeatPenalty ?? defaults.repeatPenalty),
                think = thinkToggle != null ? thinkToggle.isOn : (llmClient.CurrentConfig?.think ?? false),
                timeout = llmClient.CurrentConfig?.timeout ?? defaults.timeout
            };

            // WebLLM選択時はモデルIDとエンドポイントを自動設定
            if (config.apiType == LLMApiType.WebLLM)
            {
                config.modelName = WebLLMProvider.DefaultModelId;
                config.apiEndpoint = "";
            }

#if UNITYROOM_BUILD
            // unityroom版ではキー/エンドポイント/モデル名の入力UIを封鎖しているため、
            // 非表示フィールドに残った過去の値を保存に紛れ込ませない。
            // Geminiは常にUnityroomConfigの既定構成で保存する
            if (config.apiType == LLMApiType.Gemini)
            {
                var unityroomDefault = LLMConfig.GetUnityroomDefault();
                config.apiEndpoint = unityroomDefault.apiEndpoint;
                config.modelName = unityroomDefault.modelName;
                config.apiKey = "";  // 空にして内蔵キーへのフォールバックに委ねる
            }
#endif

            if (!config.IsValid())
            {
                SetStatus("Error: Endpoint and Model are required");
                return;
            }

            llmClient.SaveAndApplyConfig(config);

            // SaveボタンはLLM API設定 (llm_config) の検証+適用+保存専用。
            // Vision/カメラ系トグル/MaxHistory/IdleChatメッセージ等の他の項目は
            // 変更した瞬間に各ハンドラ/コントローラー側で即保存される
            SetStatus("Saved!");
            Debug.Log($"[LLMSettingsPanel] LLM config saved: API={config.apiType}");

            // WebLLM選択時: モデル未ロードならダウンロードフローを開始
            if (config.apiType == LLMApiType.WebLLM && firstRunController != null
                && firstRunController.webLLMBridge != null && !firstRunController.webLLMBridge.IsModelLoaded)
            {
                Debug.Log("[LLMSettingsPanel] WebLLM selected but model not loaded, showing download UI");
                firstRunController.ShowDownloadOnly(() =>
                {
                    Debug.Log("[LLMSettingsPanel] WebLLM model download complete");
                    OnLLMConfigured?.Invoke();
                });
                return;
            }

            OnLLMConfigured?.Invoke();
        }

        private void OnTestConnectionClicked()
        {
            var llmClient = chatManager?.llmClient;
            if (llmClient == null)
            {
                SetStatus("Error: LLMClient not found");
                return;
            }

            SetStatus("Testing...");

            // テスト前にUIの値を一時的に適用
            var testDefaults = LLMConfig.GetDefault();
            var testConfig = new LLMConfig
            {
                apiType = apiTypeDropdown != null ? GetApiTypeFromDropdownIndex(apiTypeDropdown.value) : LLMApiType.Gemini,
                apiEndpoint = endpointInputField != null ? endpointInputField.text : "",
                modelName = modelNameInputField != null ? modelNameInputField.text : "",
                apiKey = apiKeyInputField != null ? apiKeyInputField.text : "",
                extraParamsJson = extraParamsInputField != null ? extraParamsInputField.text : "",
                temperature = ParseFloat(temperatureInputField, llmClient.CurrentConfig?.temperature ?? testDefaults.temperature),
                topP = ParseFloat(topPInputField, llmClient.CurrentConfig?.topP ?? testDefaults.topP),
                topK = ParseInt(topKInputField, llmClient.CurrentConfig?.topK ?? testDefaults.topK),
                numPredict = ParseInt(numPredictInputField, llmClient.CurrentConfig?.numPredict ?? testDefaults.numPredict),
                numCtx = ParseInt(numCtxInputField, llmClient.CurrentConfig?.numCtx ?? testDefaults.numCtx),
                repeatPenalty = ParseFloat(repeatPenaltyInputField, llmClient.CurrentConfig?.repeatPenalty ?? testDefaults.repeatPenalty),
                think = thinkToggle != null ? thinkToggle.isOn : (llmClient.CurrentConfig?.think ?? false),
                timeout = llmClient.CurrentConfig?.timeout ?? testDefaults.timeout
            };

#if UNITYROOM_BUILD
            // Saveと同じ正規化: 非表示フィールドの残存値を接続テストに使わせない
            if (testConfig.apiType == LLMApiType.Gemini)
            {
                var unityroomDefault = LLMConfig.GetUnityroomDefault();
                testConfig.apiEndpoint = unityroomDefault.apiEndpoint;
                testConfig.modelName = unityroomDefault.modelName;
                testConfig.apiKey = "";
            }
#endif

            llmClient.ApplyConfig(testConfig);

            llmClient.TestConnection((success, message) =>
            {
                SetStatus(success ? "OK: Connected!" : $"Failed: {message}");
            });
        }

        // ─────────────────────────────────────
        // Max History
        // ─────────────────────────────────────

        private void OnMaxHistoryChanged(string value)
        {
            if (chatManager == null) return;

            if (int.TryParse(value, out int count) && count > 0)
            {
                chatManager.maxHistoryLength = count;
                PlayerPrefs.SetInt(PrefKey_MaxHistory, count);
                PlayerPrefs.Save();
                Debug.Log($"[LLMSettingsPanel] Max history: {count}");
            }
        }

        // ─────────────────────────────────────
        // Vision
        // ─────────────────────────────────────

        private void InitializeVisionToggle()
        {
            if (useVisionToggle != null)
            {
                useVisionToggle.onValueChanged.AddListener(OnVisionToggleChanged);
            }
        }

        private void LoadVisionToUI()
        {
            if (useVisionToggle != null && chatManager != null)
            {
                useVisionToggle.isOn = chatManager.useVision;
            }

            if (maxHistoryInputField != null && chatManager != null)
            {
                maxHistoryInputField.text = chatManager.maxHistoryLength.ToString();
            }
        }

        private void OnVisionToggleChanged(bool isOn)
        {
            if (chatManager != null)
            {
                chatManager.useVision = isOn;
                PlayerPrefs.SetInt(PrefKey_UseVision, isOn ? 1 : 0);
                PlayerPrefs.Save();
                Debug.Log($"[LLMSettingsPanel] Vision: {(isOn ? "ON" : "OFF")}");
            }
        }

        // ─────────────────────────────────────
        // カメラプレビュー
        // ─────────────────────────────────────

        private void InitializeCameraPreview()
        {
            if (cameraPreviewToggle != null)
            {
                // CharacterCameraControllerが既に設定を復元しているので、その状態をUIに反映
                var cameraCtrl = chatManager?.cameraController;
                if (cameraCtrl != null)
                {
                    cameraPreviewToggle.isOn = cameraCtrl.alwaysRender;

                    // プレビュー表示が必要な場合、RenderTextureを設定
                    if (cameraCtrl.alwaysRender && cameraPreviewImage != null)
                    {
                        var rt = cameraCtrl.GetRenderTexture();
                        if (rt != null)
                        {
                            cameraPreviewImage.texture = rt;
                            cameraPreviewImage.gameObject.SetActive(true);

                            // 再試行コルーチンがあればキャンセル
                            if (_cameraPreviewRetryCoroutine != null)
                            {
                                StopCoroutine(_cameraPreviewRetryCoroutine);
                                _cameraPreviewRetryCoroutine = null;
                            }
                        }
                        else
                        {
                            // RenderTextureがまだ準備できていない（VRM読み込み中など）
                            // → 少し待ってから再試行
                            cameraPreviewImage.gameObject.SetActive(false);

                            if (_cameraPreviewRetryCoroutine == null)
                            {
                                _cameraPreviewRetryCoroutine = StartCoroutine(RetryCameraPreview());
                            }
                        }
                    }
                    else if (cameraPreviewImage != null)
                    {
                        cameraPreviewImage.gameObject.SetActive(false);
                    }
                }
                else
                {
                    cameraPreviewToggle.isOn = false;
                    if (cameraPreviewImage != null)
                    {
                        cameraPreviewImage.gameObject.SetActive(false);
                    }
                }

                // カメラプレビューOFF時は共有画面プレビューも非表示
                if (screenCapturePreviewImage != null)
                {
                    if (cameraCtrl != null && cameraCtrl.alwaysRender)
                    {
                        UpdateScreenCapturePreview();
                    }
                    else
                    {
                        screenCapturePreviewImage.gameObject.SetActive(false);
                    }
                }

                // イベントハンドラは初回のみ登録
                if (!_isCameraPreviewInitialized)
                {
                    cameraPreviewToggle.onValueChanged.AddListener(OnCameraPreviewToggleChanged);
                    _isCameraPreviewInitialized = true;
                }
            }
        }

        /// <summary>
        /// カメラプレビューの再試行（VRM読み込み待ち）
        /// </summary>
        private System.Collections.IEnumerator RetryCameraPreview()
        {
            int maxRetries = 10;
            int retryCount = 0;
            float retryInterval = 0.5f;

            while (retryCount < maxRetries)
            {
                yield return new WaitForSeconds(retryInterval);
                retryCount++;

                var cameraCtrl = chatManager?.cameraController;
                if (cameraCtrl != null && cameraCtrl.alwaysRender && cameraPreviewImage != null)
                {
                    var rt = cameraCtrl.GetRenderTexture();
                    if (rt != null)
                    {
                        cameraPreviewImage.texture = rt;
                        cameraPreviewImage.gameObject.SetActive(true);
                        Debug.Log("[LLMSettingsPanel] Camera preview initialized successfully after retry");
                        _cameraPreviewRetryCoroutine = null;
                        yield break;
                    }
                }
            }

            Debug.LogWarning("[LLMSettingsPanel] Camera preview initialization failed after retries");
            _cameraPreviewRetryCoroutine = null;
        }

        private void OnCameraPreviewToggleChanged(bool isOn)
        {
            var cameraCtrl = chatManager?.cameraController;
            if (cameraCtrl == null)
            {
                Debug.LogWarning("[LLMSettingsPanel] CharacterCameraController not available");
                return;
            }

            cameraCtrl.SetAlwaysRender(isOn);

            if (cameraPreviewImage != null)
            {
                if (isOn)
                {
                    var rt = cameraCtrl.GetRenderTexture();
                    if (rt != null)
                    {
                        cameraPreviewImage.texture = rt;
                        cameraPreviewImage.gameObject.SetActive(true);
                    }
                }
                else
                {
                    cameraPreviewImage.gameObject.SetActive(false);
                }
            }

            // 共有画面プレビューもカメラプレビュートグルに連動
            if (screenCapturePreviewImage != null)
            {
                if (isOn)
                {
                    UpdateScreenCapturePreview();
                }
                else
                {
                    screenCapturePreviewImage.gameObject.SetActive(false);
                }
            }

            Debug.Log($"[LLMSettingsPanel] Camera preview: {(isOn ? "ON" : "OFF")}");
        }

        // ─────────────────────────────────────
        // ディスプレイ1/2（部屋の中の表示面）
        // ─────────────────────────────────────

        private Coroutine _displayWarningCoroutine;
        private Coroutine _screenCapturePreviewRetryCoroutine;

        /// <summary>
        /// パネルが閉じられる（非アクティブになる）と Coroutine が止まるため、警告表示と再試行の状態を片付ける
        /// （残すと次に開いた時に古い警告が見えたり、プレビューの再試行が二度と始まらなくなる）
        /// </summary>
        private void CleanupDisplayCoroutines()
        {
            _displayWarningCoroutine = null;
            _screenCapturePreviewRetryCoroutine = null;
            if (displayConflictWarning != null) displayConflictWarning.SetActive(false);
        }

        private void InitializeDisplayUI()
        {
            InitDisplayRow(display1, display1SourceDropdown, display1UrlInputField, display1IntervalInputField,
                OnDisplay1SourceChanged, OnDisplay1TextChanged);
            InitDisplayRow(display2, display2SourceDropdown, display2UrlInputField, display2IntervalInputField,
                OnDisplay2SourceChanged, OnDisplay2TextChanged);

            if (display1 != null) display1.OnSourceModeChanged += OnDisplay1ModeChangedInternally;
            if (display2 != null) display2.OnSourceModeChanged += OnDisplay2ModeChangedInternally;

            if (displayConflictWarning != null) displayConflictWarning.SetActive(false);
            UpdateScreenCapturePreview();
            StartPreviewRetryIfNeeded();
        }

        private static void InitDisplayRow(DisplaySurfaceController display, TMP_Dropdown dropdown,
            TMP_InputField urlField, TMP_InputField intervalField,
            UnityEngine.Events.UnityAction<int> onSourceChanged, UnityEngine.Events.UnityAction<string> onTextChanged)
        {
            if (display == null) return;

            if (dropdown != null)
            {
                // 並びは DisplaySourceMode の値順。モバイルの画面共有は背面カメラになる
                dropdown.ClearOptions();
                dropdown.AddOptions(new System.Collections.Generic.List<string>
                {
                    "OFF",
                    "WebCam",
                    display.IsMobileMode ? "Rear Camera" : "Screen Capture",
                    "URL (Snapshot)",
                    "URL (MJPEG)",
                });
                dropdown.SetValueWithoutNotify((int)display.sourceMode);
                dropdown.onValueChanged.AddListener(onSourceChanged);
            }
            if (urlField != null)
            {
                urlField.SetTextWithoutNotify(display.sourceUrl ?? "");
                urlField.onEndEdit.AddListener(onTextChanged);
            }
            if (intervalField != null)
            {
                intervalField.SetTextWithoutNotify(
                    display.urlSnapshotInterval.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                intervalField.onEndEdit.AddListener(onTextChanged);
            }
        }

        private void OnDisplay1SourceChanged(int _) =>
            ApplyDisplay(display1, display1SourceDropdown, display1UrlInputField, display1IntervalInputField);
        private void OnDisplay1TextChanged(string _) =>
            ApplyDisplay(display1, display1SourceDropdown, display1UrlInputField, display1IntervalInputField);
        private void OnDisplay2SourceChanged(int _) =>
            ApplyDisplay(display2, display2SourceDropdown, display2UrlInputField, display2IntervalInputField);
        private void OnDisplay2TextChanged(string _) =>
            ApplyDisplay(display2, display2SourceDropdown, display2UrlInputField, display2IntervalInputField);

        private void ApplyDisplay(DisplaySurfaceController display, TMP_Dropdown dropdown,
            TMP_InputField urlField, TMP_InputField intervalField)
        {
            if (display == null) return;

            var mode = dropdown != null ? (DisplaySourceMode)dropdown.value : display.sourceMode;
            string url = urlField != null ? urlField.text : display.sourceUrl;
            float interval = ReadInterval(intervalField, display.urlSnapshotInterval);

            if (!display.TrySetSource(mode, url, interval))
            {
                // WebCam / 画面共有がもう一方のディスプレイで使用中: 後から選んだ方を無効にして警告
                if (dropdown != null) dropdown.SetValueWithoutNotify((int)display.sourceMode);
                ShowDisplayConflictWarning();
                return;
            }

            UpdateScreenCapturePreview();
            StartPreviewRetryIfNeeded();
        }

        // 画面共有の終了（ブラウザ側で止めた・共有ダイアログのキャンセル）などで映すものが変わった時に表示を合わせる
        private void OnDisplay1ModeChangedInternally(DisplaySourceMode mode)
        {
            if (display1SourceDropdown != null) display1SourceDropdown.SetValueWithoutNotify((int)mode);
            UpdateScreenCapturePreview();
        }

        private void OnDisplay2ModeChangedInternally(DisplaySourceMode mode)
        {
            if (display2SourceDropdown != null) display2SourceDropdown.SetValueWithoutNotify((int)mode);
            UpdateScreenCapturePreview();
        }

        private void ShowDisplayConflictWarning()
        {
            if (displayConflictWarning == null) return;
            if (_displayWarningCoroutine != null) StopCoroutine(_displayWarningCoroutine);
            _displayWarningCoroutine = StartCoroutine(DisplayConflictWarningRoutine());
        }

        private System.Collections.IEnumerator DisplayConflictWarningRoutine()
        {
            displayConflictWarning.SetActive(true);
            yield return new WaitForSeconds(4f);
            displayConflictWarning.SetActive(false);
            _displayWarningCoroutine = null;
        }

        /// <summary>入力欄の秒数を読む（不正値は現在値のまま、0.5秒未満は0.5秒に補正して書き戻す）</summary>
        private static float ReadInterval(TMP_InputField field, float current)
        {
            if (field == null) return current;
            float value = current;
            if (float.TryParse(field.text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float parsed))
            {
                value = Mathf.Max(0.5f, parsed);
            }
            field.SetTextWithoutNotify(value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            return value;
        }

        // ── 画面共有のプレビュー（カメラプレビュー ON の時だけ、画面共有を映しているディスプレイを表示） ──

        private DisplaySurfaceController FindScreenCaptureDisplay()
        {
            if (display1 != null && display1.sourceMode == DisplaySourceMode.ScreenCapture) return display1;
            if (display2 != null && display2.sourceMode == DisplaySourceMode.ScreenCapture) return display2;
            return null;
        }

        private void UpdateScreenCapturePreview()
        {
            if (screenCapturePreviewImage == null) return;

            bool previewOn = cameraPreviewToggle == null || cameraPreviewToggle.isOn;
            var display = FindScreenCaptureDisplay();
            var tex = (previewOn && display != null) ? display.PreviewTexture : null;
            if (tex != null)
            {
                screenCapturePreviewImage.texture = tex;
                screenCapturePreviewImage.uvRect = display.PreviewFlipY ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1);
                screenCapturePreviewImage.gameObject.SetActive(true);
                return;
            }
            screenCapturePreviewImage.gameObject.SetActive(false);
        }

        // 画面共有は共有ダイアログの操作を待ってから映るため、しばらくプレビューを取り直す
        private void StartPreviewRetryIfNeeded()
        {
            if (_screenCapturePreviewRetryCoroutine != null || FindScreenCaptureDisplay() == null) return;
            _screenCapturePreviewRetryCoroutine = StartCoroutine(RetryScreenCapturePreview());
        }

        private System.Collections.IEnumerator RetryScreenCapturePreview()
        {
            for (int i = 0; i < 40; i++)
            {
                yield return new WaitForSeconds(0.5f);
                var display = FindScreenCaptureDisplay();
                if (display == null) break;
                if (display.PreviewTexture != null)
                {
                    UpdateScreenCapturePreview();
                    break;
                }
            }
            _screenCapturePreviewRetryCoroutine = null;
        }

        // ─────────────────────────────────────
        // IdleChat設定
        // ─────────────────────────────────────

        // ─────────────────────────────────────
        // 定期実行マスター（IdleChat/SleepChat/Outing 一括ON/OFF）
        // ─────────────────────────────────────

        private void InitializePeriodicSettings()
        {
            if (periodicToggle != null)
            {
                periodicToggle.onValueChanged.AddListener(OnPeriodicToggleChanged);
            }
        }

        private void LoadPeriodicToUI()
        {
            bool enabled = PeriodicExecutionSettings.IsEnabled();

            if (periodicToggle != null)
            {
                // 表示への反映のみ（onValueChangedを発火させない）
                periodicToggle.SetIsOnWithoutNotify(enabled);
            }

            // トグルが未割当でも詳細グループの表示状態は同期する
            if (periodicDetailsGroup != null)
            {
                periodicDetailsGroup.SetActive(enabled);
            }
        }

        private void OnPeriodicToggleChanged(bool isOn)
        {
            // 保存（共有マスターキー）
            PeriodicExecutionSettings.SetEnabled(isOn);

            // 参照未割当のコントローラーには反映されない（再起動時のLoadSettingsで反映される）
            if (idleChatController == null || sleepController == null || outingController == null)
            {
                Debug.LogWarning("[LLMSettingsPanel] Periodic toggle: unassigned controller reference(s), " +
                    "change applies to them after restart only");
            }

            // 3コントローラーへランタイム反映
            if (idleChatController != null)
            {
                idleChatController.SetEnabled(isOn);
            }
            sleepController?.SetPeriodicEnabled(isOn);
            outingController?.SetPeriodicEnabled(isOn);

            // 詳細設定グループの表示切替
            if (periodicDetailsGroup != null)
            {
                periodicDetailsGroup.SetActive(isOn);
            }

            Debug.Log($"[LLMSettingsPanel] Periodic execution: {(isOn ? "ON" : "OFF")}");
        }

        // ─────────────────────────────────────
        // IdleChat設定
        // ─────────────────────────────────────

        private void InitializeIdleChatSettings()
        {
            if (cooldownInputField != null)
            {
                cooldownInputField.onEndEdit.AddListener(OnCooldownChanged);
            }
        }

        private void LoadIdleChatToUI()
        {
            if (cooldownInputField != null)
            {
                cooldownInputField.text = idleChatController != null
                    ? idleChatController.cooldownDuration.ToString("F0") : "10";
            }

            if (idleChatMessageInputField != null && idleChatController != null)
            {
                idleChatMessageInputField.text = idleChatController.idlePromptMessage;
            }
        }

        private void OnCooldownChanged(string value)
        {
            if (idleChatController == null) return;
            if (float.TryParse(value, out float seconds))
            {
                idleChatController.SetCooldownDuration(seconds);
                Debug.Log($"[LLMSettingsPanel] IdleChat cooldown: {seconds}s");
            }
        }

        private void OnIdleChatMessageChanged(string value)
        {
            if (idleChatController == null) return;
            idleChatController.SetIdlePromptMessage(value);
            Debug.Log("[LLMSettingsPanel] IdleChat message updated");
        }

        // ─────────────────────────────────────
        // Cron Scheduler
        // ─────────────────────────────────────

        private void InitializeCronSchedulerToggle()
        {
            if (cronSchedulerToggle != null)
            {
                cronSchedulerToggle.onValueChanged.AddListener(OnCronSchedulerToggleChanged);
            }
            if (cronReloadButton != null)
            {
                cronReloadButton.onClick.AddListener(OnCronReloadClicked);
            }
            if (cronAutoReloadInputField != null)
            {
                cronAutoReloadInputField.onEndEdit.AddListener(OnCronAutoReloadChanged);
            }
        }

        private void LoadCronSchedulerToUI()
        {
            if (cronSchedulerToggle != null)
            {
                cronSchedulerToggle.isOn = cronScheduler != null && cronScheduler.schedulerEnabled;
            }
            if (cronAutoReloadInputField != null && cronScheduler != null)
            {
                cronAutoReloadInputField.text = cronScheduler.autoReloadInterval.ToString("F0");
            }
        }

        private void OnCronSchedulerToggleChanged(bool isOn)
        {
            if (cronScheduler == null) return;
            cronScheduler.SetEnabled(isOn);
            Debug.Log($"[LLMSettingsPanel] CronScheduler: {(isOn ? "ON" : "OFF")}");
        }

        private void OnCronReloadClicked()
        {
            if (cronScheduler == null) return;
            cronScheduler.Reload();
            Debug.Log("[LLMSettingsPanel] CronScheduler: Reload requested");
        }

        private void OnCronAutoReloadChanged(string value)
        {
            if (cronScheduler == null) return;
            if (float.TryParse(value, out float minutes))
            {
                cronScheduler.SetAutoReloadInterval(minutes);
                Debug.Log($"[LLMSettingsPanel] CronScheduler auto-reload: {(minutes > 0f ? $"{minutes}min" : "OFF")}");
            }
        }

        // ─────────────────────────────────────
        // 外部アクションフィード（受動制御・上級者向け）
        // ─────────────────────────────────────

        private void InitializeFeedSettings()
        {
            if (feedToggle != null)
            {
                feedToggle.onValueChanged.AddListener(OnFeedToggleChanged);
            }
            if (feedActionUrlInputField != null)
            {
                feedActionUrlInputField.onEndEdit.AddListener(OnFeedActionUrlChanged);
            }
            if (feedIntervalInputField != null)
            {
                feedIntervalInputField.onEndEdit.AddListener(OnFeedIntervalChanged);
            }
            if (feedContextUrlInputField != null)
            {
                feedContextUrlInputField.onEndEdit.AddListener(OnFeedContextUrlChanged);
            }
            if (feedCameraUrlInputField != null)
            {
                feedCameraUrlInputField.onEndEdit.AddListener(OnFeedCameraUrlChanged);
            }
            if (feedPublishIntervalInputField != null)
            {
                feedPublishIntervalInputField.onEndEdit.AddListener(OnFeedPublishIntervalChanged);
            }

            if (feedVoiceToggle != null)
            {
                feedVoiceToggle.onValueChanged.AddListener(OnFeedVoiceToggleChanged);
            }

            if (feedVoiceUrlInputField != null)
            {
                feedVoiceUrlInputField.onEndEdit.AddListener(OnFeedVoiceUrlChanged);
            }

            if (feedThinkingVoiceToggle != null)
            {
                feedThinkingVoiceToggle.onValueChanged.AddListener(OnFeedThinkingVoiceToggleChanged);
            }

            if (feedThinkingPitchInputField != null)
            {
                feedThinkingPitchInputField.onEndEdit.AddListener(OnFeedThinkingPitchChanged);
            }
            if (feedHelpButton != null)
            {
                feedHelpButton.onClick.AddListener(OnFeedHelpClicked);
            }
        }

        private void LoadFeedToUI()
        {
            bool enabled = externalActionFeedController != null && externalActionFeedController.feedEnabled;

            if (feedToggle != null)
            {
                // 表示への反映のみ（onValueChangedを発火させない）
                feedToggle.SetIsOnWithoutNotify(enabled);
            }

            if (feedDetailsGroup != null)
            {
                feedDetailsGroup.SetActive(enabled);
            }

            if (feedActionUrlInputField != null && externalActionFeedController != null)
            {
                feedActionUrlInputField.text = externalActionFeedController.actionSubscribeUrl;
            }

            if (feedIntervalInputField != null && externalActionFeedController != null)
            {
                feedIntervalInputField.text = externalActionFeedController.subscribeInterval.ToString("F0");
            }

            if (feedContextUrlInputField != null && externalActionFeedController != null)
            {
                feedContextUrlInputField.text = externalActionFeedController.contextPublishUrl;
            }

            if (feedCameraUrlInputField != null && externalActionFeedController != null)
            {
                feedCameraUrlInputField.text = externalActionFeedController.cameraPublishUrl;
            }

            if (feedPublishIntervalInputField != null && externalActionFeedController != null)
            {
                feedPublishIntervalInputField.text = externalActionFeedController.publishInterval.ToString("F0");
            }

            if (feedVoiceToggle != null && externalActionFeedController != null)
            {
                feedVoiceToggle.SetIsOnWithoutNotify(externalActionFeedController.voiceEnabled);
            }

            if (feedVoiceUrlInputField != null && externalActionFeedController != null)
            {
                feedVoiceUrlInputField.text = externalActionFeedController.voiceSubscribeUrl;
            }

            if (feedThinkingVoiceToggle != null && externalActionFeedController != null)
            {
                feedThinkingVoiceToggle.SetIsOnWithoutNotify(externalActionFeedController.thinkingVoiceEnabled);
            }

            if (feedThinkingPitchInputField != null && externalActionFeedController != null)
            {
                feedThinkingPitchInputField.text = externalActionFeedController.thinkingVoicePitch.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private void OnFeedToggleChanged(bool isOn)
        {
            if (externalActionFeedController != null)
            {
                externalActionFeedController.SetEnabled(isOn);
            }

            if (feedDetailsGroup != null)
            {
                feedDetailsGroup.SetActive(isOn);
            }

            Debug.Log($"[LLMSettingsPanel] External action feed: {(isOn ? "ON" : "OFF")}");
        }

        private void OnFeedActionUrlChanged(string value)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetActionSubscribeUrl(value);
            Debug.Log("[LLMSettingsPanel] Feed action URL updated");
        }

        private void OnFeedIntervalChanged(string value)
        {
            if (externalActionFeedController == null) return;
            if (float.TryParse(value, out float seconds))
            {
                externalActionFeedController.SetSubscribeInterval(seconds);
                Debug.Log($"[LLMSettingsPanel] Feed subscribe interval: {(seconds > 0f ? $"{seconds}s" : "OFF")}");
            }
        }

        private void OnFeedContextUrlChanged(string value)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetContextPublishUrl(value);
            Debug.Log("[LLMSettingsPanel] Feed context URL updated");
        }

        private void OnFeedCameraUrlChanged(string value)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetCameraPublishUrl(value);
            Debug.Log("[LLMSettingsPanel] Feed camera URL updated");
        }

        private void OnFeedPublishIntervalChanged(string value)
        {
            if (externalActionFeedController == null) return;
            if (float.TryParse(value, out float seconds))
            {
                externalActionFeedController.SetPublishInterval(seconds);
                Debug.Log($"[LLMSettingsPanel] Feed publish interval: {(seconds > 0f ? $"{seconds}s" : "OFF")}");
            }
        }

        private void OnFeedVoiceToggleChanged(bool isOn)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetVoiceEnabled(isOn);
            Debug.Log($"[LLMSettingsPanel] Feed voice playback: {(isOn ? "ON" : "OFF")}");
        }

        private void OnFeedVoiceUrlChanged(string value)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetVoiceSubscribeUrl(value);
            Debug.Log("[LLMSettingsPanel] Feed voice URL updated");
        }

        private void OnFeedThinkingVoiceToggleChanged(bool isOn)
        {
            if (externalActionFeedController == null) return;
            externalActionFeedController.SetThinkingVoiceEnabled(isOn);
            Debug.Log($"[LLMSettingsPanel] Feed thinking voice: {(isOn ? "ON" : "OFF")}");
        }

        private void OnFeedThinkingPitchChanged(string value)
        {
            if (externalActionFeedController == null) return;
            if (float.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float pitch))
            {
                externalActionFeedController.SetThinkingVoicePitch(pitch);
                // クランプ後の値を表示に戻す
                if (feedThinkingPitchInputField != null)
                {
                    feedThinkingPitchInputField.SetTextWithoutNotify(
                        externalActionFeedController.thinkingVoicePitch.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                }
                Debug.Log($"[LLMSettingsPanel] Feed thinking voice pitch: {externalActionFeedController.thinkingVoicePitch:F2}");
            }
            else if (feedThinkingPitchInputField != null)
            {
                // 数値でない入力は現在値に書き戻す（表示と設定値のズレ防止）
                feedThinkingPitchInputField.SetTextWithoutNotify(
                    externalActionFeedController.thinkingVoicePitch.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private void OnFeedHelpClicked()
        {
            if (string.IsNullOrEmpty(feedHelpUrl)) return;
            Application.OpenURL(feedHelpUrl);
        }

        // ─────────────────────────────────────
        // Sleep設定
        // ─────────────────────────────────────

        private void InitializeSleepSettings()
        {
            if (dreamIntervalInputField != null)
                dreamIntervalInputField.onEndEdit.AddListener(OnDreamIntervalChanged);
            if (dreamPromptInputField != null)
                dreamPromptInputField.onEndEdit.AddListener(OnDreamPromptChanged);
            if (wakeUpMessageInputField != null)
                wakeUpMessageInputField.onEndEdit.AddListener(OnWakeUpMessageChanged);
        }

        private void LoadSleepToUI()
        {
            if (sleepController == null) return;

            if (dreamIntervalInputField != null)
                dreamIntervalInputField.text = sleepController.dreamInterval.ToString("F0");
            if (dreamPromptInputField != null)
                dreamPromptInputField.text = sleepController.dreamPromptMessage;
            if (wakeUpMessageInputField != null)
                wakeUpMessageInputField.text = sleepController.wakeUpSystemMessage;
        }

        private void OnDreamIntervalChanged(string value)
        {
            if (sleepController == null) return;
            if (float.TryParse(value, out float minutes))
            {
                sleepController.SetDreamInterval(minutes);
                Debug.Log($"[LLMSettingsPanel] Sleep dream interval: {minutes}min");
            }
        }

        private void OnDreamPromptChanged(string value)
        {
            if (sleepController == null) return;
            sleepController.SetDreamPromptMessage(value);
            Debug.Log("[LLMSettingsPanel] Sleep dream prompt updated");
        }

        private void OnWakeUpMessageChanged(string value)
        {
            if (sleepController == null) return;
            sleepController.SetWakeUpSystemMessage(value);
            Debug.Log("[LLMSettingsPanel] Sleep wake-up message updated");
        }

        // ─────────────────────────────────────
        // Outing設定
        // ─────────────────────────────────────

        private void InitializeOutingSettings()
        {
            if (outingIntervalInputField != null)
                outingIntervalInputField.onEndEdit.AddListener(OnOutingIntervalChanged);
            if (outingPromptInputField != null)
                outingPromptInputField.onEndEdit.AddListener(OnOutingPromptChanged);
            if (entryPromptInputField != null)
                entryPromptInputField.onEndEdit.AddListener(OnEntryPromptChanged);
        }

        private void LoadOutingToUI()
        {
            if (outingController == null) return;

            if (outingIntervalInputField != null)
                outingIntervalInputField.text = outingController.outingMessageInterval.ToString("F0");
            if (outingPromptInputField != null)
                outingPromptInputField.text = outingController.outingPromptMessage;
            if (entryPromptInputField != null)
                entryPromptInputField.text = outingController.entryPromptMessage;
        }

        private void OnOutingIntervalChanged(string value)
        {
            if (outingController == null) return;
            if (float.TryParse(value, out float minutes))
            {
                outingController.SetOutingMessageInterval(minutes);
                Debug.Log($"[LLMSettingsPanel] Outing interval: {minutes}min");
            }
        }

        private void OnOutingPromptChanged(string value)
        {
            if (outingController == null) return;
            outingController.SetOutingPromptMessage(value);
            Debug.Log("[LLMSettingsPanel] Outing prompt updated");
        }

        private void OnEntryPromptChanged(string value)
        {
            if (outingController == null) return;
            outingController.SetEntryPromptMessage(value);
            Debug.Log("[LLMSettingsPanel] Entry prompt updated");
        }

        // ─────────────────────────────────────
        // ステータス表示
        // ─────────────────────────────────────

        private void SetStatus(string message)
        {
            if (statusText != null)
            {
                statusText.text = message;
            }
        }

        // ─────────────────────────────────────
        // ヘルパー
        // ─────────────────────────────────────

        private static float ParseFloat(TMP_InputField field, float fallback)
        {
            if (field != null && float.TryParse(field.text, out float value))
                return value;
            return fallback;
        }

        private static int ParseInt(TMP_InputField field, int fallback)
        {
            if (field != null && int.TryParse(field.text, out int value))
                return value;
            return fallback;
        }
    }
}
