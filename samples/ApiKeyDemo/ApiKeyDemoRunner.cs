using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Plafomo.ApiKeyDemo
{
    /// <summary>
    /// Sample scene runner. The shipped ApiKeyDemo.unity scene hosts this
    /// component on a single empty GameObject; ALL UI is built at runtime
    /// (Canvas + EventSystem + panels), so the scene file stays tiny and
    /// version-robust.
    ///
    /// UI (English, minimal):
    ///   - personal API key input + [Save key] button
    ///   - [Report test unlock] button
    ///   - status line + scrolling log of per-item results
    ///
    /// BEFORE USING: set your game's PUBLIC app key in <see cref="DemoAppKey"/>
    /// and a real achievement origin_id from your Plafomo catalog in
    /// <see cref="DemoAchievementOriginId"/>. Unknown origin_ids come back as
    /// rejected/unknown_achievement — which also demonstrates the result log.
    /// </summary>
    public class ApiKeyDemoRunner : MonoBehaviour
    {
        // ==== EDIT ME: your game's PUBLIC Plafomo app key (plfm_...) ====
        private const string DemoAppKey = "REPLACE_WITH_YOUR_PUBLIC_APP_KEY";
        // ==== EDIT ME: an origin_id from your game's Plafomo achievement catalog ====
        private const string DemoAchievementOriginId = "demo_achievement_1";

        private InputField _keyInput;
        private Text _statusText;
        private Text _logText;
        private Text _pendingText;
        private Font _font;

        private readonly ConcurrentQueue<string> _logLines = new ConcurrentQueue<string>();
        private readonly List<string> _logHistory = new List<string>();
        private int _testCounter;

        private void Start()
        {
            PlafomoSDK.BatchReported += OnBatchReported;
            BuildUi();

            try
            {
                PlafomoSDK.Initialize(new PlafomoSdkConfig
                {
                    AppKey = DemoAppKey,
                    GameVersion = "1.0.0-demo"
                });
                AppendLog("SDK initialized. Device fingerprint: " + DeviceFingerprint.GetOrGenerate());
                AppendLog("Pending unlocks: " + PlafomoSDK.PendingCount);
            }
            catch (Exception e)
            {
                SetStatus("Initialize failed: " + e.Message);
                AppendLog("Initialize failed: " + e.Message);
            }
        }

        private void OnDestroy()
        {
            PlafomoSDK.BatchReported -= OnBatchReported;
        }

        private void Update()
        {
            // BatchReported fires on the SDK pump thread — drain it here (main thread).
            string line;
            bool any = false;
            while (_logLines.TryDequeue(out line))
            {
                AppendLog(line);
                any = true;
            }
            if (any && _logText != null)
            {
                _logText.text = string.Join("\n", _logHistory.ToArray());
            }
            if (_pendingText != null && PlafomoSDK.IsInitialized)
            {
                _pendingText.text = "Pending unlocks: " + PlafomoSDK.PendingCount;
            }
        }

        // ---------- UI construction ----------

        private void BuildUi()
        {
            _font = ResolveFont();

            // EventSystem (needed for InputField/Button interaction)
            if (FindObjectOfType<EventSystem>() == null)
            {
                GameObject es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }

            // Canvas
            GameObject canvasGo = new GameObject("DemoCanvas");
            canvasGo.transform.SetParent(transform, false);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            canvasGo.AddComponent<GraphicRaycaster>();

            // Panel (centered, with vertical layout)
            GameObject panelGo = CreateUiObject("Panel", canvasGo.transform);
            RectTransform panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(760, 560);
            Image panelImage = panelGo.AddComponent<Image>();
            panelImage.color = new Color(0.12f, 0.1f, 0.2f, 0.95f);
            VerticalLayoutGroup layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 20, 20);
            layout.spacing = 10;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            AppendUiText(panelGo.transform, "Title", "Plafomo SDK — personal API key demo", 26, TextAnchor.UpperLeft, Color.white, true);
            AppendUiText(panelGo.transform,
                "Hint",
                "1) Paste your personal API key (Plafomo dashboard → Developer API Key, shown once) and press Save.\n" +
                "2) Press Report test unlock — the result appears in the log below.",
                15, TextAnchor.UpperLeft, new Color(0.8f, 0.8f, 0.85f), false);

            // Key input row: [InputField][Save key]
            GameObject rowGo = CreateUiObject("KeyRow", panelGo.transform);
            HorizontalLayoutGroup rowLayout = rowGo.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = true;
            rowLayout.childForceExpandHeight = false;
            LayoutElement rowHeight = rowGo.AddComponent<LayoutElement>();
            rowHeight.preferredHeight = 40;

            _keyInput = BuildInputField(rowGo.transform);
            Button saveButton = BuildButton(rowGo.transform, "Save key", OnSaveKeyClicked);
            LayoutElement saveWidth = saveButton.gameObject.AddComponent<LayoutElement>();
            saveWidth.preferredWidth = 140;

            _statusText = AppendUiText(panelGo.transform, "Status", "Key status: not set", 16, TextAnchor.UpperLeft, new Color(1f, 0.85f, 0.4f), false);
            BuildButton(panelGo.transform, "Report test unlock", OnReportTestClicked);
            _pendingText = AppendUiText(panelGo.transform, "Pending", "Pending unlocks: 0", 14, TextAnchor.UpperLeft, new Color(0.7f, 0.7f, 0.8f), false);

            // Log area (grows; capped by AppendLog)
            _logText = AppendUiText(panelGo.transform, "Log", "", 14, TextAnchor.UpperLeft, new Color(0.85f, 1f, 0.85f), false);
            LayoutElement logHeight = _logText.gameObject.AddComponent<LayoutElement>();
            logHeight.preferredHeight = 180;
            logHeight.flexibleHeight = 1;
        }

        private InputField BuildInputField(Transform parent)
        {
            GameObject go = CreateUiObject("KeyInput", parent);
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(1f, 1f, 1f, 0.92f);

            GameObject textGo = CreateUiObject("Text", go.transform);
            RectTransform textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10, 4);
            textRect.offsetMax = new Vector2(-10, -4);
            Text textStyle = textGo.AddComponent<Text>();
            textStyle.font = _font;
            textStyle.fontSize = 16;
            textStyle.color = Color.black;
            textStyle.supportRichText = false;

            GameObject placeholderGo = CreateUiObject("Placeholder", go.transform);
            RectTransform phRect = placeholderGo.AddComponent<RectTransform>();
            phRect.anchorMin = Vector2.zero;
            phRect.anchorMax = Vector2.one;
            phRect.offsetMin = new Vector2(10, 4);
            phRect.offsetMax = new Vector2(-10, -4);
            Text placeholderStyle = placeholderGo.AddComponent<Text>();
            placeholderStyle.font = _font;
            placeholderStyle.fontSize = 16;
            placeholderStyle.color = new Color(0f, 0f, 0f, 0.35f);
            placeholderStyle.text = "plfk_...";

            InputField input = go.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = textStyle;
            input.placeholder = placeholderStyle;
            input.contentType = InputField.ContentType.Standard;
            input.lineType = InputField.LineType.SingleLine;
            input.characterValidation = InputField.CharacterValidation.None;
            return input;
        }

        private Button BuildButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = CreateUiObject("Button_" + label.Replace(' ', '_'), parent);
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.76f, 0.11f, 0.5f, 1f); // plafomo pink
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 40;

            GameObject textGo = CreateUiObject("Text", go.transform);
            RectTransform textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;
            Text textStyle = textGo.AddComponent<Text>();
            textStyle.font = _font;
            textStyle.fontSize = 17;
            textStyle.color = Color.white;
            textStyle.alignment = TextAnchor.MiddleCenter;
            textStyle.text = label;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = bg;
            button.onClick.AddListener(onClick);
            return button;
        }

        private Text AppendUiText(Transform parent, string name, string content, int fontSize, TextAnchor anchor, Color color, bool isTitle)
        {
            GameObject go = CreateUiObject(name, parent);
            Text text = go.AddComponent<Text>();
            text.font = _font;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = anchor;
            text.text = content;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.preferredHeight = isTitle ? 36 : -1; // -1 = driven by content
            return text;
        }

        private static GameObject CreateUiObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static Font ResolveFont()
        {
            // Unity 2022.2+: built-in "LegacyRuntime.ttf"; older: "Arial"; final fallback: OS font.
            try { Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); if (f != null) return f; }
            catch { /* older Unity: resource missing */ }
            try { Font f = Resources.GetBuiltinResource<Font>("Arial"); if (f != null) return f; }
            catch { /* no builtin */ }
            try { return Font.CreateDynamicFontFromOSFont("Arial", 16); }
            catch { return null; }
        }

        // ---------- actions ----------

        private void OnSaveKeyClicked()
        {
            string key = _keyInput != null ? _keyInput.text : null;
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(key.Trim()))
            {
                SetStatus("Enter your API key first.");
                return;
            }
            bool ok = PlafomoSDK.SetPlayerKey(key.Trim());
            SetStatus(ok
                ? "Key saved. Reporting enabled — queued unlocks will be sent automatically."
                : "Invalid key format (expected plfk_<16-hex>_<43-char-base64url-secret>).");
            if (ok && _keyInput != null) _keyInput.text = string.Empty; // don't leave the key on screen
            AppendLog(ok ? "Player key saved (reporting enabled)." : "Key rejected: invalid format.");
        }

        private void OnReportTestClicked()
        {
            if (!PlafomoSDK.IsInitialized)
            {
                SetStatus("SDK is not initialized (check DemoAppKey).");
                return;
            }
            _testCounter++;
            try
            {
                PlafomoSDK.ReportUnlock(DemoAchievementOriginId, playtimeSeconds: 600);
                AppendLog("Queued test unlock #" + _testCounter + " (" + DemoAchievementOriginId + ")");
                SetStatus("Test unlock queued — watch the log for the server's per-item result.");
            }
            catch (Exception e)
            {
                AppendLog("ReportUnlock failed: " + e.Message);
                SetStatus("ReportUnlock failed: " + e.Message);
            }
        }

        private void SetStatus(string message)
        {
            if (_statusText != null) _statusText.text = "Status: " + message;
        }

        private void AppendLog(string line)
        {
            _logHistory.Add(line);
            while (_logHistory.Count > 40) _logHistory.RemoveAt(0);
        }

        // Called on the SDK's background pump thread.
        private void OnBatchReported(UnlockBatchResult result)
        {
            if (result.Success)
            {
                foreach (UnlockItemResult item in result.Results)
                {
                    _logLines.Enqueue(item.OriginId + " -> " + item.Status +
                                      (string.IsNullOrEmpty(item.Reason) ? "" : " (" + item.Reason + ")"));
                }
                if (result.Results.Count == 0)
                    _logLines.Enqueue("batch ok (no items)");
            }
            else
            {
                _logLines.Enqueue("batch error: " + result.Error + " (HTTP " + result.StatusCode + ")");
            }
        }
    }
}
