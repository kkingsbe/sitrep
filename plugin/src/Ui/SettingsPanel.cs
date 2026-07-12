using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sitrep.Config;
using Sitrep.Tts;
using System.Linq;

namespace Sitrep.Ui
{
    public class SettingsPanel
    {
        private bool _visible = true;
        private GameObject _root;
        private readonly AppConfig _config;
        private readonly System.Action _testTtsCallback;
        private int _selectedVoiceIndex;
        private bool _autoAssign;
        private readonly System.Action<bool> _onChatToggle;
        private readonly System.Collections.Generic.List<TextMeshProUGUI> _voiceButtonLabels =
            new System.Collections.Generic.List<TextMeshProUGUI>();
        private readonly System.Collections.Generic.List<Image> _voiceButtonBg =
            new System.Collections.Generic.List<Image>();

        private CursorLockMode _prevLockState;
        private bool _prevCursorVisible;

        private const float PanelWidth = 380f;
        private const float PanelHeight = 520f;

        public SettingsPanel(AppConfig config, System.Action testTtsCallback, System.Action<bool> onChatToggle = null)
        {
            _config = config;
            _testTtsCallback = testTtsCallback;
            _onChatToggle = onChatToggle;
            _selectedVoiceIndex = VoiceMetadata.All.FindIndex(v => v.Id == config.SelectedVoice);
            if (_selectedVoiceIndex < 0) _selectedVoiceIndex = 0;
            _autoAssign = config.AutoAssignVoices;
        }

        public void Create()
        {
            _prevLockState = Cursor.lockState;
            _prevCursorVisible = Cursor.visible;

            _root = new GameObject("SitrepSettingsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            Object.DontDestroyOnLoad(_root);

            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            if (Object.FindObjectOfType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var esGo = new GameObject("SitrepEventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(UnityEngine.EventSystems.StandaloneInputModule));
                Object.DontDestroyOnLoad(esGo);
            }

            var rootRt = _root.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(RawImage));
            panelGo.transform.SetParent(_root.transform, false);
            var panelRt = panelGo.GetComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            panelRt.anchoredPosition = Vector2.zero;
            var panelImage = panelGo.GetComponent<RawImage>();
            panelImage.texture = TextureFactory.CreatePanelBackground(64, 64, UiColors.BgPanel, UiColors.BorderPanel, 2f);
            panelImage.color = Color.white;

            var titleGo = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(panelGo.transform, false);
            var titleRt = titleGo.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0, 1);
            titleRt.anchorMax = new Vector2(1, 1);
            titleRt.pivot = new Vector2(0.5f, 1);
            titleRt.sizeDelta = new Vector2(-20, 30);
            titleRt.anchoredPosition = new Vector2(0, -10);
            var titleText = titleGo.GetComponent<TextMeshProUGUI>();
            titleText.font = FontLoader.GetDefaultFont();
            titleText.fontSize = 16;
            titleText.fontStyle = FontStyles.Bold;
            titleText.color = UiColors.HudGreen;
            titleText.alignment = TextAlignmentOptions.Center;
            titleText.text = ">> SITREP COMMS CONFIG <<";

            var slGo = new GameObject("Scanlines", typeof(RectTransform), typeof(RawImage));
            slGo.transform.SetParent(panelGo.transform, false);
            var slRt = slGo.GetComponent<RectTransform>();
            slRt.anchorMin = Vector2.zero;
            slRt.anchorMax = Vector2.one;
            slRt.offsetMin = Vector2.zero;
            slRt.offsetMax = Vector2.zero;
            var slImage = slGo.GetComponent<RawImage>();
            slImage.texture = TextureFactory.CreateScanlineTexture(4, 6);
            slImage.color = Color.white;
            slImage.raycastTarget = false;

            var scrollGo = new GameObject("ScrollArea", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelGo.transform, false);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(8, 8);
            scrollRt.offsetMax = new Vector2(-8, -35);

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var vpRt = viewportGo.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.offsetMin = Vector2.zero;
            vpRt.offsetMax = Vector2.zero;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0, 1);
            contentRt.anchorMax = new Vector2(1, 1);
            contentRt.pivot = new Vector2(0, 1);
            contentRt.sizeDelta = new Vector2(0, 800);

            var scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.content = contentRt;
            scrollRect.viewport = viewportGo.GetComponent<RectTransform>();
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var animator = _root.AddComponent<UiAnimator>();
            animator.Init(slImage);

            BuildControls(contentGo, contentRt);
        }

        private void BuildControls(GameObject contentParent, RectTransform contentRt)
        {
            float y = -10f;

            y = AddToggle(contentParent, "AUTO-ASSIGN VOICES", 0, y, 340, 22, _autoAssign, val =>
            {
                _autoAssign = val;
                _config.AutoAssignVoices = val;
                RefreshVoiceButtons();
            }) - 10;

            y = AddLabel(contentParent, "VOICE PROFILE", y) - 4;
            var voiceNames = VoiceMetadata.All.Select(v => $"{v.Name} ({v.Id})").ToArray();
            for (int i = 0; i < voiceNames.Length; i++)
            {
                int idx = i;
                var btnGo = AddButton(contentParent, voiceNames[i], 0, y, 340, 22, () =>
                {
                    _selectedVoiceIndex = idx;
                    _config.SelectedVoice = VoiceMetadata.All[_selectedVoiceIndex].Id;
                    RefreshVoiceButtons();
                });
                _voiceButtonLabels.Add(btnGo.GetComponentInChildren<TextMeshProUGUI>());
                _voiceButtonBg.Add(btnGo.GetComponent<Image>());
                y -= 24;
            }
            y -= 10;

            y = AddLabel(contentParent, "SPEED", y) - 4;
            y = AddSlider(contentParent, "speedSlider", 0, y, 340, 14, _config.Speed, 0.5f, 2f, val => _config.Speed = val) - 6;

            y = AddLabel(contentParent, "VOLUME", y) - 4;
            y = AddSlider(contentParent, "volSlider", 0, y, 340, 14, _config.Volume, 0f, 10f, val => _config.Volume = val) - 6;

            y = AddToggle(contentParent, "RADIO EFFECT", 0, y, 340, 22, _config.RadioEffect, val => _config.RadioEffect = val) - 6;

            y = AddLabel(contentParent, "SIGNAL QUALITY", y) - 4;
            y = AddSlider(contentParent, "qualSlider", 0, y, 340, 14, _config.SignalQuality, 0f, 1f, val => _config.SignalQuality = val) - 6;

            y = AddLabel(contentParent, "DSP DEPTH", y) - 4;
            y = AddSlider(contentParent, "dspSlider", 0, y, 340, 14, _config.DspDepth, 0f, 1f, val => _config.DspDepth = val) - 8;

            y = AddToggle(contentParent, "CHAT OVERLAY", 0, y, 340, 22, _config.ChatOverlayEnabled, val => { _config.ChatOverlayEnabled = val; _onChatToggle?.Invoke(val); }) - 6;
            y = AddActionButton(contentParent, "[ SAVE CONFIG ]", 0, y, 340, 28, () => _config.Save()) - 6;
            y = AddActionButton(contentParent, "[ TEST VOICE ]", 0, y, 340, 28, () => _testTtsCallback?.Invoke()) - 6;

            RefreshVoiceButtons();
            contentRt.sizeDelta = new Vector2(0, Mathf.Abs(y) + 20);
        }

        private void RefreshVoiceButtons()
        {
            var textColorActive = _autoAssign ? UiColors.TextPrimary * 0.5f : UiColors.HudGreen;
            var textColorInactive = _autoAssign ? UiColors.TextPrimary * 0.35f : UiColors.TextPrimary;
            var bgColor = _autoAssign ? UiColors.BgPanelRaised * 0.5f : UiColors.BgPanelRaised;

            for (int i = 0; i < _voiceButtonLabels.Count; i++)
            {
                _voiceButtonLabels[i].color = i == _selectedVoiceIndex ? textColorActive : textColorInactive;
                if (i < _voiceButtonBg.Count)
                    _voiceButtonBg[i].color = bgColor;
            }
        }

        private float AddLabel(GameObject parent, string text, float y)
        {
            var go = new GameObject("Label_" + text, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(340, 18);
            rt.anchoredPosition = new Vector2(10, y);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = FontLoader.GetDefaultFont();
            tmp.fontSize = 11;
            tmp.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
            tmp.color = UiColors.TextSecondary;
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Left;
            return y - 20;
        }

        private float AddSlider(GameObject parent, string name, float x, float y, float w, float h,
            float initial, float min, float max, System.Action<float> onChanged)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Slider));
            go.transform.SetParent(parent.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(10, y);

            var slider = go.GetComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = initial;
            slider.wholeNumbers = false;
            slider.onValueChanged.AddListener(new UnityEngine.Events.UnityAction<float>(onChanged));

            // Background track
            var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(go.transform, false);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0, 0.5f);
            bgRt.anchorMax = new Vector2(1, 0.5f);
            bgRt.sizeDelta = new Vector2(0, 4);
            bgRt.anchoredPosition = Vector2.zero;
            bgGo.GetComponent<Image>().color = UiColors.BorderSubtle;

            // Fill area
            var fillAreaGo = new GameObject("Fill Area", typeof(RectTransform));
            fillAreaGo.transform.SetParent(go.transform, false);
            var faRt = fillAreaGo.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0, 0);
            faRt.anchorMax = new Vector2(1, 1);
            faRt.offsetMin = new Vector2(0, 2);
            faRt.offsetMax = new Vector2(0, -2);

            // Fill
            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(fillAreaGo.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            fillGo.GetComponent<Image>().color = UiColors.HudGreen;
            slider.fillRect = fillRt;

            // Handle slide area — inset by half handle width
            var handleAreaGo = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleAreaGo.transform.SetParent(go.transform, false);
            var handleAreaRt = handleAreaGo.GetComponent<RectTransform>();
            handleAreaRt.anchorMin = Vector2.zero;
            handleAreaRt.anchorMax = Vector2.one;
            handleAreaRt.offsetMin = new Vector2(5, 0);
            handleAreaRt.offsetMax = new Vector2(-5, 0);

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(handleAreaGo.transform, false);
            var handleRt = handleGo.GetComponent<RectTransform>();
            handleRt.sizeDelta = new Vector2(10, 12);
            handleGo.GetComponent<Image>().color = UiColors.HudGreen;
            slider.handleRect = handleRt;
            slider.direction = Slider.Direction.LeftToRight;
            slider.targetGraphic = handleGo.GetComponent<Image>();

            return y - h - 4;
        }

        private float AddToggle(GameObject parent, string label, float x, float y, float w, float h,
            bool initial, System.Action<bool> onChanged)
        {
            var go = new GameObject("Toggle_" + label, typeof(RectTransform), typeof(Toggle));
            go.transform.SetParent(parent.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(10, y);

            var toggle = go.GetComponent<Toggle>();
            toggle.isOn = initial;
            toggle.onValueChanged.AddListener(new UnityEngine.Events.UnityAction<bool>(onChanged));

            var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(go.transform, false);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = new Vector2(0, 1);
            bgRt.pivot = new Vector2(0, 0.5f);
            bgRt.sizeDelta = new Vector2(h, 0);
            bgRt.anchoredPosition = Vector2.zero;
            var bgImage = bgGo.GetComponent<Image>();
            bgImage.color = UiColors.BorderPanel;
            toggle.targetGraphic = bgImage;

            var checkGo = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
            checkGo.transform.SetParent(bgGo.transform, false);
            var checkRt = checkGo.GetComponent<RectTransform>();
            checkRt.anchorMin = Vector2.zero;
            checkRt.anchorMax = Vector2.one;
            checkRt.offsetMin = new Vector2(2, 2);
            checkRt.offsetMax = new Vector2(-2, -2);
            var checkImage = checkGo.GetComponent<Image>();
            checkImage.color = UiColors.HudGreen;
            toggle.graphic = checkImage;

            var labelGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(go.transform, false);
            var labelRt = labelGo.GetComponent<RectTransform>();
            labelRt.anchorMin = new Vector2(0, 0);
            labelRt.anchorMax = new Vector2(1, 1);
            labelRt.offsetMin = new Vector2(h + 8, 0);
            labelRt.offsetMax = Vector2.zero;
            var tmp = labelGo.GetComponent<TextMeshProUGUI>();
            tmp.font = FontLoader.GetDefaultFont();
            tmp.fontSize = 12;
            tmp.color = UiColors.TextPrimary;
            tmp.text = label;
            tmp.alignment = TextAlignmentOptions.Left;

            return y - h;
        }

        private GameObject AddButton(GameObject parent, string text, float x, float y, float w, float h, System.Action onClick)
        {
            var go = new GameObject("Btn_" + text, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x + 10, y);

            go.GetComponent<Image>().color = UiColors.BgPanelRaised;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(new UnityEngine.Events.UnityAction(onClick));
            var colors = btn.colors;
            colors.highlightedColor = UiColors.BorderPanel;
            colors.selectedColor = UiColors.BorderPanel;
            colors.pressedColor = UiColors.HudGreenDim;
            btn.colors = colors;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(go.transform, false);
            var textRt = textGo.GetComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;
            var tmp = textGo.GetComponent<TextMeshProUGUI>();
            tmp.font = FontLoader.GetDefaultFont();
            tmp.fontSize = 12;
            tmp.color = UiColors.TextPrimary;
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Center;

            return go;
        }

        private float AddActionButton(GameObject parent, string text, float x, float y, float w, float h, System.Action onClick)
        {
            var go = new GameObject("ActionBtn_" + text, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x + 10, y);

            go.GetComponent<Image>().color = UiColors.BorderPanel;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(new UnityEngine.Events.UnityAction(onClick));
            var colors = btn.colors;
            colors.highlightedColor = UiColors.HudGreen;
            colors.selectedColor = UiColors.HudGreen;
            colors.pressedColor = UiColors.HudGreenDim;
            btn.colors = colors;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(go.transform, false);
            var textRt = textGo.GetComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;
            var tmp = textGo.GetComponent<TextMeshProUGUI>();
            tmp.font = FontLoader.GetDefaultFont();
            tmp.fontSize = 12;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = UiColors.TextPrimary;
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Center;

            return y - h;
        }

        public void Toggle()
        {
            _visible = !_visible;
            if (_root != null)
                _root.SetActive(_visible);

            if (_visible)
            {
                _prevLockState = Cursor.lockState;
                _prevCursorVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = _prevLockState;
                Cursor.visible = _prevCursorVisible;
            }
        }

        public void OnGUI()
        {
        }

        public void Destroy()
        {
            if (_root != null)
                Object.Destroy(_root);
        }
    }
}
