using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using TMPro;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using CyanNook.Core;
using CyanNook.Character;
using CyanNook.Chat;
using CyanNook.CameraControl;

namespace CyanNook.UI
{
    /// <summary>
    /// アバター設定パネル
    /// VRMモデル選択、アニメーションセット、カメラ高さ、プロンプト編集
    /// </summary>
    public class AvatarSettingsPanel : MonoBehaviour
    {
        // PlayerPrefsキー（復元は各コントローラー側: CharacterSetup/ChatManager）
        private const string PrefKey_VrmFileName = SettingsKeys.VrmFileName;
        private const string PrefKey_CharacterPrompt = SettingsKeys.CharacterPrompt;
        private const string PrefKey_ResponseFormat = SettingsKeys.ResponseFormat;
        private const string PrefKey_ResponseFormatLocked = "avatar_responseFormatLocked";

        [Header("References")]
        public CharacterSetup characterSetup;
        public ChatManager chatManager;
        public DynamicCameraController cameraController;
        public SleepController sleepController;

        [Header("UI - Model")]
        [Tooltip("VRMモデル選択ドロップダウン")]
        public TMP_Dropdown modelDropdown;

        [Header("UI - Animation Set")]
        [Tooltip("アニメーションセット選択ドロップダウン（現在はplaceholder）")]
        public TMP_Dropdown animationSetDropdown;

        [Header("UI - Camera")]
        [Tooltip("カメラ高さ入力")]
        public TMP_InputField cameraHeightInputField;

        [Tooltip("カメラルックアットON/OFF")]
        public Toggle cameraLookAtToggle;

        [Tooltip("最小FOV（近距離時・望遠）")]
        public TMP_InputField minFovInputField;

        [Tooltip("最大FOV（遠距離時・広角）")]
        public TMP_InputField maxFovInputField;

        [Header("UI - Sleep")]
        // 睡眠時間はキャラ性の設定（定期実行OFFでも睡眠演出は発生するため
        // LLM設定ではなくこちらに配置）。値の保持と永続化は SleepController 側
        [Tooltip("デフォルト睡眠時間（分）。0で無制限")]
        public TMP_InputField defaultSleepDurationInputField;

        [Tooltip("最小睡眠時間（分）")]
        public TMP_InputField minSleepDurationInputField;

        [Tooltip("最大睡眠時間（分）")]
        public TMP_InputField maxSleepDurationInputField;

        [Header("UI - Prompt")]
        [Tooltip("キャラクター設定プロンプト入力")]
        public TMP_InputField characterPromptInputField;

        [Tooltip("レスポンスフォーマットプロンプト入力")]
        public TMP_InputField responseFormatInputField;

        [Tooltip("レスポンスフォーマットのロックトグル")]
        public Toggle responseFormatLockToggle;

        [Header("UI - Buttons")]
        [Tooltip("設定保存ボタン")]
        public Button saveButton;

        [Tooltip("アバター再読み込みボタン")]
        public Button reloadButton;

        [Header("UI - Status")]
        [Tooltip("ステータス表示")]
        public TMP_Text statusText;

        // VRMファイル一覧
        private List<string> _vrmFileNames = new List<string>();

        // マニフェスト読み込み用データクラス
        [System.Serializable]
        private class FileManifest
        {
            public string[] files;
        }

        // 保存済み設定の復元は各コントローラー側で行う
        // （VRMファイル名=CharacterSetup.Awake、プロンプト=ChatManager.Awake。
        // パネルの初期アクティブ状態に依存させないため）

        private void OnEnable()
        {
            // パネル表示時に最新の状態を反映
            RefreshVrmFileList();
            LoadSettingsToUI();

            // カメラルックアット状態を反映
            if (cameraLookAtToggle != null && cameraController != null)
            {
                cameraLookAtToggle.isOn = cameraController.IsLookAtEnabled;
            }
        }

        private void Start()
        {

            // ボタンイベント
            if (saveButton != null)
            {
                saveButton.onClick.AddListener(OnSaveClicked);
            }
            if (reloadButton != null)
            {
                reloadButton.onClick.AddListener(OnReloadClicked);
            }

            // カメラ高さ変更
            if (cameraHeightInputField != null)
            {
                cameraHeightInputField.onEndEdit.AddListener(OnCameraHeightChanged);
            }

            // カメラルックアットトグル
            if (cameraLookAtToggle != null)
            {
                cameraLookAtToggle.onValueChanged.AddListener(OnCameraLookAtToggleChanged);
            }

            // FOV設定変更
            if (minFovInputField != null)
            {
                minFovInputField.onEndEdit.AddListener(OnMinFovChanged);
            }

            if (maxFovInputField != null)
            {
                maxFovInputField.onEndEdit.AddListener(OnMaxFovChanged);
            }

            // 睡眠時間変更
            if (defaultSleepDurationInputField != null)
                defaultSleepDurationInputField.onEndEdit.AddListener(OnDefaultSleepDurationChanged);
            if (minSleepDurationInputField != null)
                minSleepDurationInputField.onEndEdit.AddListener(OnMinSleepDurationChanged);
            if (maxSleepDurationInputField != null)
                maxSleepDurationInputField.onEndEdit.AddListener(OnMaxSleepDurationChanged);

            // レスポンスフォーマットのロックトグル
            if (responseFormatLockToggle != null)
            {
                responseFormatLockToggle.onValueChanged.AddListener(OnResponseFormatLockChanged);
            }

            // プロンプトのマルチライン対応は MultiLineInputFieldFix コンポーネントで行う

            // アニメーションセット（placeholder）
            if (animationSetDropdown != null)
            {
                animationSetDropdown.ClearOptions();
                animationSetDropdown.AddOptions(new List<string> { "Chr001" });
                animationSetDropdown.interactable = false; // 現在は固定
            }
        }

        private void OnDestroy()
        {
            if (saveButton != null)
                saveButton.onClick.RemoveListener(OnSaveClicked);
            if (reloadButton != null)
                reloadButton.onClick.RemoveListener(OnReloadClicked);
            if (cameraHeightInputField != null)
                cameraHeightInputField.onEndEdit.RemoveListener(OnCameraHeightChanged);
            if (cameraLookAtToggle != null)
                cameraLookAtToggle.onValueChanged.RemoveListener(OnCameraLookAtToggleChanged);
            if (minFovInputField != null)
                minFovInputField.onEndEdit.RemoveListener(OnMinFovChanged);
            if (maxFovInputField != null)
                maxFovInputField.onEndEdit.RemoveListener(OnMaxFovChanged);
            if (defaultSleepDurationInputField != null)
                defaultSleepDurationInputField.onEndEdit.RemoveListener(OnDefaultSleepDurationChanged);
            if (minSleepDurationInputField != null)
                minSleepDurationInputField.onEndEdit.RemoveListener(OnMinSleepDurationChanged);
            if (maxSleepDurationInputField != null)
                maxSleepDurationInputField.onEndEdit.RemoveListener(OnMaxSleepDurationChanged);
            if (responseFormatLockToggle != null)
                responseFormatLockToggle.onValueChanged.RemoveListener(OnResponseFormatLockChanged);
        }

        // ─────────────────────────────────────
        // VRMファイル一覧
        // ─────────────────────────────────────

        /// <summary>
        /// StreamingAssets/VRM/ からVRMファイル一覧を取得してDropdownに反映
        /// WebGLではマニフェストから非同期読み込み、Editor/Standaloneではローカルファイルシステムから取得
        /// </summary>
        private void RefreshVrmFileList()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            _ = RefreshVrmFileListFromManifestAsync();
#else
            RefreshVrmFileListLocal();
#endif
        }

        /// <summary>
        /// Editor/Standalone: ローカルファイルシステムからVRM一覧を取得
        /// </summary>
        private void RefreshVrmFileListLocal()
        {
            _vrmFileNames.Clear();

            string vrmFolder = Path.Combine(Application.streamingAssetsPath, "VRM");

            if (Directory.Exists(vrmFolder))
            {
                string[] files = Directory.GetFiles(vrmFolder, "*.vrm");
                foreach (string filePath in files)
                {
                    _vrmFileNames.Add(Path.GetFileName(filePath));
                }
            }

            UpdateModelDropdown();
        }

        /// <summary>
        /// WebGL: マニフェストからVRM一覧を非同期取得
        /// </summary>
        private async Task RefreshVrmFileListFromManifestAsync()
        {
            _vrmFileNames.Clear();

            // ドロップダウンに読み込み中表示
            if (modelDropdown != null)
            {
                modelDropdown.ClearOptions();
                modelDropdown.AddOptions(new List<string> { "(Loading...)" });
                modelDropdown.interactable = false;
            }

            string manifestUrl = Path.Combine(Application.streamingAssetsPath, "file_manifest.json");

            try
            {
                using (var request = UnityWebRequest.Get(manifestUrl))
                {
                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        await Task.Yield();
                    }

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        Debug.LogError($"[AvatarSettingsPanel] Failed to load manifest: {request.error}");
                        UpdateModelDropdown();
                        return;
                    }

                    var manifest = JsonUtility.FromJson<FileManifest>(request.downloadHandler.text);
                    if (manifest?.files != null)
                    {
                        foreach (string filePath in manifest.files)
                        {
                            // "VRM/*.vrm" にマッチするエントリのみ
                            if (filePath.StartsWith("VRM/") && filePath.EndsWith(".vrm"))
                            {
                                _vrmFileNames.Add(filePath.Substring("VRM/".Length));
                            }
                        }
                    }
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[AvatarSettingsPanel] Manifest load error: {ex.Message}");
            }

            UpdateModelDropdown();
        }

        /// <summary>
        /// VRMファイル一覧をDropdownに反映（共通処理）
        /// </summary>
        private void UpdateModelDropdown()
        {
            if (modelDropdown == null) return;

            modelDropdown.ClearOptions();

            if (_vrmFileNames.Count > 0)
            {
                modelDropdown.interactable = true;
                modelDropdown.AddOptions(_vrmFileNames);

                // 現在のファイル名に対応するインデックスを選択
                string currentFileName = characterSetup != null ? characterSetup.vrmFileName : "";
                int currentIndex = _vrmFileNames.IndexOf(currentFileName);
                if (currentIndex >= 0)
                {
                    modelDropdown.value = currentIndex;
                }
            }
            else
            {
                modelDropdown.AddOptions(new List<string> { "(No VRM files found)" });
                modelDropdown.interactable = false;
            }
        }

        /// <summary>
        /// 選択中のVRMファイル名を取得
        /// </summary>
        private string GetSelectedVrmFileName()
        {
            if (modelDropdown == null || _vrmFileNames.Count == 0) return "";
            int index = modelDropdown.value;
            return index >= 0 && index < _vrmFileNames.Count ? _vrmFileNames[index] : "";
        }

        // ─────────────────────────────────────
        // 設定の読み書き
        // ─────────────────────────────────────

        /// <summary>
        /// 現在の設定をUIに反映
        /// </summary>
        private void LoadSettingsToUI()
        {
            // カメラ高さ
            if (cameraHeightInputField != null && cameraController != null)
            {
                cameraHeightInputField.text = cameraController.GetCameraHeight().ToString("F2");
            }

            // FOV設定
            if (minFovInputField != null && cameraController != null)
            {
                minFovInputField.text = cameraController.GetMinFov().ToString("F1");
            }

            if (maxFovInputField != null && cameraController != null)
            {
                maxFovInputField.text = cameraController.GetMaxFov().ToString("F1");
            }

            // 睡眠時間
            if (sleepController != null)
            {
                if (defaultSleepDurationInputField != null)
                    defaultSleepDurationInputField.text = sleepController.defaultSleepDuration.ToString();
                if (minSleepDurationInputField != null)
                    minSleepDurationInputField.text = sleepController.minSleepDuration.ToString();
                if (maxSleepDurationInputField != null)
                    maxSleepDurationInputField.text = sleepController.maxSleepDuration.ToString();
            }

            // キャラクター設定プロンプト
            if (characterPromptInputField != null && chatManager != null)
            {
                characterPromptInputField.text = chatManager.characterPrompt ?? "";
            }

            // レスポンスフォーマットプロンプト
            if (responseFormatInputField != null && chatManager != null)
            {
                responseFormatInputField.text = chatManager.responseFormatPrompt ?? "";
            }

            // レスポンスフォーマットのロック状態
            if (responseFormatLockToggle != null)
            {
                bool locked = PlayerPrefs.GetInt(PrefKey_ResponseFormatLocked, 1) == 1;
                responseFormatLockToggle.isOn = locked;
                if (responseFormatInputField != null)
                {
                    responseFormatInputField.interactable = !locked;
                }
            }
        }

        // ─────────────────────────────────────
        // カメラ高さ
        // ─────────────────────────────────────

        private void OnCameraHeightChanged(string value)
        {
            if (cameraController == null) return;

            if (float.TryParse(value, out float height))
            {
                cameraController.SetCameraHeight(height);
                Debug.Log($"[AvatarSettingsPanel] Camera height: {height}m");
            }
        }

        /// <summary>
        /// カメラルックアットトグル変更
        /// </summary>
        private void OnCameraLookAtToggleChanged(bool isOn)
        {
            if (cameraController == null)
            {
                Debug.LogWarning("[AvatarSettingsPanel] CameraController not available");
                return;
            }

            cameraController.SetLookAtEnabled(isOn);
            Debug.Log($"[AvatarSettingsPanel] Camera Look At: {(isOn ? "ON" : "OFF")}");
        }

        /// <summary>
        /// 最小FOV変更
        /// </summary>
        private void OnMinFovChanged(string value)
        {
            if (cameraController == null) return;

            if (float.TryParse(value, out float fov))
            {
                cameraController.SetMinFov(fov);
                // 実際に適用された値（Clamp後）を表示
                minFovInputField.text = cameraController.GetMinFov().ToString("F1");
                Debug.Log($"[AvatarSettingsPanel] Min FOV: {cameraController.GetMinFov()}");
            }
        }

        /// <summary>
        /// 最大FOV変更
        /// </summary>
        private void OnMaxFovChanged(string value)
        {
            if (cameraController == null) return;

            if (float.TryParse(value, out float fov))
            {
                cameraController.SetMaxFov(fov);
                // 実際に適用された値（Clamp後）を表示
                maxFovInputField.text = cameraController.GetMaxFov().ToString("F1");
                Debug.Log($"[AvatarSettingsPanel] Max FOV: {cameraController.GetMaxFov()}");
            }
        }

        // ─────────────────────────────────────
        // 睡眠時間
        // ─────────────────────────────────────

        private void OnDefaultSleepDurationChanged(string value)
        {
            if (sleepController == null) return;
            if (int.TryParse(value, out int minutes))
            {
                sleepController.SetDefaultSleepDuration(minutes);
                // 負の値などは補正されるため、実際の値を書き戻す
                defaultSleepDurationInputField.text = sleepController.defaultSleepDuration.ToString();
                Debug.Log(sleepController.defaultSleepDuration <= 0
                    ? "[AvatarSettingsPanel] Sleep default duration: unlimited"
                    : $"[AvatarSettingsPanel] Sleep default duration: {sleepController.defaultSleepDuration}min");
            }
        }

        private void OnMinSleepDurationChanged(string value)
        {
            if (sleepController == null) return;
            if (int.TryParse(value, out int minutes))
            {
                sleepController.SetMinSleepDuration(minutes);
                Debug.Log($"[AvatarSettingsPanel] Sleep min duration: {minutes}min");
            }
        }

        private void OnMaxSleepDurationChanged(string value)
        {
            if (sleepController == null) return;
            if (int.TryParse(value, out int minutes))
            {
                sleepController.SetMaxSleepDuration(minutes);
                Debug.Log($"[AvatarSettingsPanel] Sleep max duration: {minutes}min");
            }
        }

        // ─────────────────────────────────────
        // レスポンスフォーマットロック
        // ─────────────────────────────────────

        private void OnResponseFormatLockChanged(bool isLocked)
        {
            if (responseFormatInputField != null)
            {
                responseFormatInputField.interactable = !isLocked;
            }
        }

        // ─────────────────────────────────────
        // ボタンアクション
        // ─────────────────────────────────────

        /// <summary>
        /// 設定保存
        /// </summary>
        private void OnSaveClicked()
        {
            // VRMファイル名
            string selectedVrm = GetSelectedVrmFileName();
            if (!string.IsNullOrEmpty(selectedVrm))
            {
                PlayerPrefs.SetString(PrefKey_VrmFileName, selectedVrm);
            }

            // カメラ設定（高さ、ルックアット）
            if (cameraController != null)
            {
                cameraController.SaveSettings();
            }

            // キャラクター設定プロンプト
            if (characterPromptInputField != null && chatManager != null)
            {
                chatManager.characterPrompt = characterPromptInputField.text;
                PlayerPrefs.SetString(PrefKey_CharacterPrompt, characterPromptInputField.text);
            }

            // レスポンスフォーマットプロンプト
            if (responseFormatInputField != null && chatManager != null)
            {
                chatManager.responseFormatPrompt = responseFormatInputField.text;
                PlayerPrefs.SetString(PrefKey_ResponseFormat, responseFormatInputField.text);
            }

            // レスポンスフォーマットのロック状態
            if (responseFormatLockToggle != null)
            {
                PlayerPrefs.SetInt(PrefKey_ResponseFormatLocked, responseFormatLockToggle.isOn ? 1 : 0);
            }

            PlayerPrefs.Save();
            SetStatus("Saved!");
            Debug.Log("[AvatarSettingsPanel] Settings saved");
        }

        /// <summary>
        /// アバター再読み込み
        /// </summary>
        private void OnReloadClicked()
        {
            if (characterSetup == null)
            {
                SetStatus("Error: CharacterSetup not found");
                return;
            }

            string selectedVrm = GetSelectedVrmFileName();
            if (string.IsNullOrEmpty(selectedVrm))
            {
                SetStatus("Error: No VRM selected");
                return;
            }

            SetStatus("Reloading...");
            characterSetup.ReloadVrm(selectedVrm);
            SetStatus($"Loaded: {selectedVrm}");
            Debug.Log($"[AvatarSettingsPanel] Reload VRM: {selectedVrm}");
        }

        private void SetStatus(string message)
        {
            if (statusText != null)
            {
                statusText.text = message;
            }
        }
    }
}
