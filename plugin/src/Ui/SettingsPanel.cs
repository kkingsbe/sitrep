using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sitrep.Config;
using Sitrep.Tts;

namespace Sitrep.Ui
{
    /// <summary>
    /// SITREP Comms Console — tabbed two-pane settings window.
    /// Tabs: VOICE (two-pane voice browser), RADIO (DSP), PLAYERS (override summary), OVERLAY.
    /// Public API: Active, IsVisible, ContainsMouse, Toggle, Destroy.
    /// </summary>
    public class SettingsPanel
    {
        public static SettingsPanel Active { get; private set; }

        private const float PanelWidth = 600f;
        private const float PanelHeight = 520f;
        private const float HeaderHeight = 40f;
        private const float TabBarHeight = 34f;
        private const float FooterHeight = 44f;

        private enum Tab { Voice = 0, Radio = 1, Players = 2, Overlay = 3 }
        private enum VoiceFilter { All, Favorites, Female, Male }

        private readonly AppConfig _config;
        private readonly System.Action<string, bool?> _previewCallback;
        private readonly System.Action<bool> _onChatToggle;
        private readonly System.Func<TtsStatusSnapshot> _statusProvider;

        private bool _visible = false;
        private bool _dirty;
        private GameObject _root;
        private RectTransform _panelRt;

        private CursorLockMode _prevLockState;
        private bool _prevCursorVisible;

        // tabs
        private Tab _currentTab = Tab.Voice;
        private GameObject[] _pages;
        private TextMeshProUGUI[] _tabLabels;
        private GameObject[] _tabUnderlines;
        private RawImage _statusDot;
        private TextMeshProUGUI _statusLabel;
        private GameObject _statusPopover;
        private TextMeshProUGUI _statusDetail;

        // voice tab
        private VoiceFilter _voiceFilter = VoiceFilter.All;
        private string _searchText = "";
        private RectTransform _voiceListContent;
        private ScrollRect _voiceScroll;
        private readonly List<VoiceRowRefs> _voiceRows = new List<VoiceRowRefs>();
        private Button[] _filterButtons;
        private TextMeshProUGUI _selNameLabel;
        private TextMeshProUGUI _selMetaLabel;
        private UiFactory.SliderRow _speedSlider;
        private UiFactory.SliderRow _volumeSlider;
        private TextMeshProUGUI _favVoiceLabel;

        // radio tab
        private UiFactory.SliderRow _qualitySlider;
        private UiFactory.SliderRow _depthSlider;
        private UiFactory.SliderRow _squelchVolumeSlider;
        private readonly List<PresetRefs> _presets = new List<PresetRefs>();
        private TextMeshProUGUI _customPresetLabel;

        // players tab
        private RectTransform _playersContent;
        private GameObject _playersScrollGo;
        private GameObject _playersEmptyGo;
        private TMP_InputField _playerNameInput;

        // footer
        private TextMeshProUGUI _footerStatus;
        private Button _saveButton;
        private TextMeshProUGUI _saveLabel;
        private PreviewMode _previewMode;
        private UiFactory.SegmentedControl _previewModeControl;

        private class VoiceRowRefs
        {
            public string VoiceId;
            public Image Background;
            public Button Button;
            public RawImage FavoriteIcon;
        }

        private class PresetRefs
        {
            public RadioPreset Preset;
            public Image Background;
            public TextMeshProUGUI Label;
        }

        public SettingsPanel(AppConfig config, System.Action<string, bool?> previewCallback,
            System.Action<bool> onChatToggle = null,
            System.Func<TtsStatusSnapshot> statusProvider = null)
        {
            _config = config;
            _previewCallback = previewCallback;
            _onChatToggle = onChatToggle;
            _statusProvider = statusProvider;
            _previewMode = config.RadioEffect ? PreviewMode.Radio : PreviewMode.Clean;
        }

        // ---------------------------------------------------------------- create

        public void Create()
        {
            Active = this;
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

            // main panel
            // main panel — 9-slice frame: border stays exactly 3 canvas units
            // at any size, so it can never stretch into the 10-unit padding
            var panelImg = UiFactory.CreatePanel(_root.transform, "Panel", UiColors.BgPanel, UiColors.BorderPanel, 1);
            _panelRt = panelImg.rectTransform;
            _panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            _panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            _panelRt.pivot = new Vector2(0.5f, 0.5f);
            _panelRt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            _panelRt.anchoredPosition = Vector2.zero;

            BuildHeader();
            BuildTabBar();
            BuildContent();
            BuildFooter();

            SelectTab(Tab.Voice);
            ApplyUiScale(_config.UiScale);
            RefreshFooterStatus();
            RefreshEngineStatus();
            _root.SetActive(false);
        }

        private void BuildHeader()
        {
            var headerGo = UiFactory.CreateObject("Header", _panelRt.transform, typeof(Image));
            var headerRt = UiFactory.Rect(headerGo);
            headerRt.anchorMin = new Vector2(0, 1);
            headerRt.anchorMax = new Vector2(1, 1);
            headerRt.pivot = new Vector2(0.5f, 1);
            headerRt.sizeDelta = new Vector2(0, HeaderHeight);
            headerRt.anchoredPosition = Vector2.zero;
            headerGo.GetComponent<Image>().color = UiColors.BgHeader;

            // subtle scanlines confined to the header
            var slGo = UiFactory.CreateObject("Scanlines", headerGo.transform, typeof(RawImage));
            UiFactory.Fill(slGo, 0, 0, 0, 0);
            var slImage = slGo.GetComponent<RawImage>();
            slImage.texture = TextureFactory.CreateScanlineTexture(4, 6);
            slImage.color = Color.white;
            slImage.raycastTarget = false;
            var animator = _root.AddComponent<UiAnimator>();
            animator.Init(slImage);

            // bottom divider
            var divider = UiFactory.CreateBar(headerGo.transform, "Divider", UiColors.BorderPanel);
            var divRt = UiFactory.Rect(divider.gameObject);
            divRt.anchorMin = new Vector2(0, 0);
            divRt.anchorMax = new Vector2(1, 0);
            divRt.pivot = new Vector2(0.5f, 0);
            divRt.sizeDelta = new Vector2(0, 1);
            divRt.anchoredPosition = Vector2.zero;

            // title, left aligned
            var title = UiFactory.CreateLabel(headerGo.transform, "Title", "SITREP COMMS CONSOLE",
                14, UiColors.HudGreen, TextAlignmentOptions.Left, FontStyles.Bold);
            var titleRt = UiFactory.Rect(title.gameObject);
            titleRt.anchorMin = Vector2.zero;
            titleRt.anchorMax = Vector2.one;
            titleRt.offsetMin = new Vector2(14, 0);
            titleRt.offsetMax = new Vector2(-120, 0);

            // status indicator + text
            var dotGo = UiFactory.CreateObject("StatusDot", headerGo.transform, typeof(RawImage));
            var dotRt = UiFactory.Rect(dotGo);
            dotRt.anchorMin = new Vector2(1, 0.5f);
            dotRt.anchorMax = new Vector2(1, 0.5f);
            dotRt.pivot = new Vector2(1, 0.5f);
            dotRt.sizeDelta = new Vector2(8, 8);
            dotRt.anchoredPosition = new Vector2(-114, 0);
            var dot = dotGo.GetComponent<RawImage>();
            dot.texture = TextureFactory.CreateCircleTexture(8);
            dot.color = UiColors.HudGreen;
            dot.raycastTarget = false;
            _statusDot = dot;

            var status = UiFactory.CreateLabel(headerGo.transform, "Status", "TTS LOADING",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            var statusRt = UiFactory.Rect(status.gameObject);
            statusRt.anchorMin = new Vector2(1, 0);
            statusRt.anchorMax = new Vector2(1, 1);
            statusRt.pivot = new Vector2(1, 0.5f);
            statusRt.sizeDelta = new Vector2(66, 0);
            statusRt.anchoredPosition = new Vector2(-44, 0);
            _statusLabel = status;

            var statusBtn = UiFactory.CreateButton(headerGo.transform, "StatusButton", "",
                ToggleStatusPopover, bgColor: Color.clear);
            var statusBtnRt = UiFactory.Rect(statusBtn.gameObject);
            statusBtnRt.anchorMin = new Vector2(1, 0);
            statusBtnRt.anchorMax = Vector2.one;
            statusBtnRt.pivot = new Vector2(1, 0.5f);
            statusBtnRt.sizeDelta = new Vector2(92, 0);
            statusBtnRt.anchoredPosition = new Vector2(-38, 0);

            _statusPopover = UiFactory.CreatePanel(_panelRt, "StatusPopover",
                UiColors.BgPanelRaised, UiColors.BorderPanel, 1).gameObject;
            var popoverRt = UiFactory.Rect(_statusPopover);
            popoverRt.anchorMin = new Vector2(1, 1);
            popoverRt.anchorMax = new Vector2(1, 1);
            popoverRt.pivot = new Vector2(1, 1);
            popoverRt.sizeDelta = new Vector2(260, 48);
            popoverRt.anchoredPosition = new Vector2(-38, -HeaderHeight + 1);
            _statusDetail = UiFactory.CreateLabel(_statusPopover.transform, "Detail", "",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left);
            UiFactory.Fill(_statusDetail.gameObject, 10, 7, 10, 7);
            _statusDetail.enableWordWrapping = true;
            _statusPopover.SetActive(false);

            // close button
            var closeBtn = UiFactory.CreateButton(headerGo.transform, "CloseBtn", "X",
                () => { if (_visible) Toggle(); },
                fontSize: 13, bold: true, bgColor: UiColors.BgHeader, textColor: UiColors.TextSecondary);
            var closeRt = UiFactory.Rect(closeBtn.gameObject);
            closeRt.anchorMin = new Vector2(1, 0.5f);
            closeRt.anchorMax = new Vector2(1, 0.5f);
            closeRt.pivot = new Vector2(1, 0.5f);
            closeRt.sizeDelta = new Vector2(30, 26);
            closeRt.anchoredPosition = new Vector2(-6, 0);

            // whole header is the drag handle
            var drag = headerGo.AddComponent<WindowDragHandler>();
            drag.Init(_panelRt, _root.GetComponent<RectTransform>());
        }

        private void ToggleStatusPopover()
        {
            if (_statusPopover == null) return;
            RefreshEngineStatus();
            _statusPopover.SetActive(!_statusPopover.activeSelf);
            if (_statusPopover.activeSelf)
                _statusPopover.transform.SetAsLastSibling();
        }

        public void RefreshEngineStatus()
        {
            if (_statusLabel == null || _statusDot == null) return;
            var snapshot = _statusProvider != null
                ? _statusProvider()
                : new TtsStatusSnapshot(TtsUiState.Loading, "Initializing TTS engine.");
            Color color = StatusColor(snapshot.State);
            _statusLabel.text = UiPresentationPolicy.StatusLabel(snapshot.State);
            _statusLabel.color = color;
            _statusDot.color = color;
            if (_statusDetail != null)
                _statusDetail.text = snapshot.Detail;
        }

        private static Color StatusColor(TtsUiState state)
        {
            switch (state)
            {
                case TtsUiState.Ready: return UiColors.HudGreen;
                case TtsUiState.Error: return UiColors.HudRed;
                default: return UiColors.HudAmber;
            }
        }

        private void BuildTabBar()
        {
            var tabBarGo = UiFactory.CreateObject("TabBar", _panelRt.transform, typeof(Image));
            var tabBarRt = UiFactory.Rect(tabBarGo);
            tabBarRt.anchorMin = new Vector2(0, 1);
            tabBarRt.anchorMax = new Vector2(1, 1);
            tabBarRt.pivot = new Vector2(0.5f, 1);
            tabBarRt.sizeDelta = new Vector2(0, TabBarHeight);
            tabBarRt.anchoredPosition = new Vector2(0, -HeaderHeight);
            tabBarGo.GetComponent<Image>().color = UiColors.BgPanel;

            var hlg = tabBarGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 2;
            hlg.padding = new RectOffset(8, 8, 0, 0);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            // bottom divider (excluded from the HLG so it does not consume a tab slot)
            var divider = UiFactory.CreateBar(tabBarGo.transform, "Divider", UiColors.BorderSubtle);
            divider.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var divRt = UiFactory.Rect(divider.gameObject);
            divRt.anchorMin = new Vector2(0, 0);
            divRt.anchorMax = new Vector2(1, 0);
            divRt.pivot = new Vector2(0.5f, 0);
            divRt.sizeDelta = new Vector2(0, 1);
            divRt.anchoredPosition = Vector2.zero;

            var names = new[] { "VOICE", "RADIO", "PLAYERS", "OVERLAY" };
            _tabLabels = new TextMeshProUGUI[names.Length];
            _tabUnderlines = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var go = UiFactory.CreateObject("Tab_" + names[i], tabBarGo.transform,
                    typeof(Image), typeof(Button), typeof(LayoutElement));
                var img = go.GetComponent<Image>();
                img.color = Color.clear;
                var btn = go.GetComponent<Button>();
                btn.targetGraphic = img;
                var cb = btn.colors;
                cb.normalColor = Color.clear;
                cb.highlightedColor = new Color(UiColors.HoverBg.r, UiColors.HoverBg.g, UiColors.HoverBg.b, 0.6f);
                cb.pressedColor = UiColors.HudGreenDim;
                cb.fadeDuration = 0.08f;
                btn.colors = cb;
                btn.onClick.AddListener(new UnityEngine.Events.UnityAction(() => SelectTab((Tab)idx)));

                _tabLabels[i] = UiFactory.CreateLabel(go.transform, "Label", names[i], 10,
                    UiColors.TextSecondary, TextAlignmentOptions.Center, FontStyles.Bold);
                UiFactory.Fill(_tabLabels[i].gameObject, 4, 0, 4, 0);

                var underline = UiFactory.CreateBar(go.transform, "Underline", UiColors.HudGreen);
                var urt = UiFactory.Rect(underline.gameObject);
                urt.anchorMin = new Vector2(0.15f, 0);
                urt.anchorMax = new Vector2(0.85f, 0);
                urt.pivot = new Vector2(0.5f, 0);
                urt.sizeDelta = new Vector2(0, 2);
                urt.anchoredPosition = Vector2.zero;
                _tabUnderlines[i] = underline.gameObject;
            }
        }

        private void BuildContent()
        {
            var contentGo = UiFactory.CreateObject("Content", _panelRt.transform);
            var contentRt = UiFactory.Rect(contentGo);
            contentRt.anchorMin = Vector2.zero;
            contentRt.anchorMax = Vector2.one;
            contentRt.offsetMin = new Vector2(10, FooterHeight + 6);
            contentRt.offsetMax = new Vector2(-10, -(HeaderHeight + TabBarHeight + 6));

            _pages = new GameObject[4];
            _pages[(int)Tab.Voice] = CreatePage(contentGo.transform, "VoicePage");
            _pages[(int)Tab.Radio] = CreatePage(contentGo.transform, "RadioPage");
            _pages[(int)Tab.Players] = CreatePage(contentGo.transform, "PlayersPage");
            _pages[(int)Tab.Overlay] = CreatePage(contentGo.transform, "OverlayPage");

            BuildVoiceTab(_pages[(int)Tab.Voice]);
            BuildRadioTab(_pages[(int)Tab.Radio]);
            BuildPlayersTab(_pages[(int)Tab.Players]);
            BuildOverlayTab(_pages[(int)Tab.Overlay]);
        }

        private static GameObject CreatePage(Transform parent, string name)
        {
            var go = UiFactory.CreateObject(name, parent);
            UiFactory.Fill(go, 0, 0, 0, 0);
            return go;
        }

        private void BuildFooter()
        {
            var footerGo = UiFactory.CreateObject("Footer", _panelRt.transform, typeof(Image));
            var footerRt = UiFactory.Rect(footerGo);
            footerRt.anchorMin = new Vector2(0, 0);
            footerRt.anchorMax = new Vector2(1, 0);
            footerRt.pivot = new Vector2(0.5f, 0);
            footerRt.sizeDelta = new Vector2(0, FooterHeight);
            footerRt.anchoredPosition = Vector2.zero;
            footerGo.GetComponent<Image>().color = UiColors.BgHeader;

            var divider = UiFactory.CreateBar(footerGo.transform, "Divider", UiColors.BorderSubtle);
            var divRt = UiFactory.Rect(divider.gameObject);
            divRt.anchorMin = new Vector2(0, 1);
            divRt.anchorMax = new Vector2(1, 1);
            divRt.pivot = new Vector2(0.5f, 1);
            divRt.sizeDelta = new Vector2(0, 1);
            divRt.anchoredPosition = Vector2.zero;

            var shortcut = UiFactory.CreateLabel(footerGo.transform, "Shortcut",
                "SIT / CTRL+F1 CLOSES", 8, UiColors.TextMuted,
                TextAlignmentOptions.Left, FontStyles.Bold);
            var shortcutRt = UiFactory.Rect(shortcut.gameObject);
            shortcutRt.anchorMin = new Vector2(0, 0);
            shortcutRt.anchorMax = new Vector2(0, 1);
            shortcutRt.pivot = new Vector2(0, 0.5f);
            shortcutRt.sizeDelta = new Vector2(126, 0);
            shortcutRt.anchoredPosition = new Vector2(14, 0);

            _footerStatus = UiFactory.CreateLabel(footerGo.transform, "StatusLabel", "",
                8, UiColors.HudAmber, TextAlignmentOptions.Left, FontStyles.Bold);
            var statusRt = UiFactory.Rect(_footerStatus.gameObject);
            statusRt.anchorMin = new Vector2(0, 0);
            statusRt.anchorMax = new Vector2(0, 1);
            statusRt.pivot = new Vector2(0, 0.5f);
            statusRt.sizeDelta = new Vector2(98, 0);
            statusRt.anchoredPosition = new Vector2(140, 0);

            _previewModeControl = UiFactory.CreateSegmentedControl(footerGo.transform,
                "PreviewMode", "CLEAN", "RADIO", firstSelected =>
                {
                    _previewMode = firstSelected ? PreviewMode.Clean : PreviewMode.Radio;
                });
            var modeRt = UiFactory.Rect(_previewModeControl.FirstButton.transform.parent.gameObject);
            modeRt.anchorMin = new Vector2(1, 0.5f);
            modeRt.anchorMax = new Vector2(1, 0.5f);
            modeRt.pivot = new Vector2(1, 0.5f);
            modeRt.sizeDelta = new Vector2(108, 26);
            modeRt.anchoredPosition = new Vector2(-202, 0);
            _previewModeControl.SetFirstSelected(_previewMode == PreviewMode.Clean);

            var previewBtn = UiFactory.CreateButton(footerGo.transform, "PreviewBtn",
                UiPresentationPolicy.PreviewLabel, () => Preview(_config.SelectedVoice),
                fontSize: 9, bold: true, bgColor: UiColors.BgPanelRaised);
            var previewRt = UiFactory.Rect(previewBtn.gameObject);
            previewRt.anchorMin = new Vector2(1, 0.5f);
            previewRt.anchorMax = new Vector2(1, 0.5f);
            previewRt.pivot = new Vector2(1, 0.5f);
            previewRt.sizeDelta = new Vector2(82, 26);
            previewRt.anchoredPosition = new Vector2(-108, 0);

            var saveBtn = UiFactory.CreateButton(footerGo.transform, "SaveBtn", "SAVE CHANGES",
                SaveConfig, fontSize: 9, bold: true,
                bgColor: UiColors.BorderPanel, textColor: UiColors.HudGreen);
            _saveButton = saveBtn;
            _saveLabel = saveBtn.GetComponentInChildren<TextMeshProUGUI>();
            var saveRt = UiFactory.Rect(saveBtn.gameObject);
            saveRt.anchorMin = new Vector2(1, 0.5f);
            saveRt.anchorMax = new Vector2(1, 0.5f);
            saveRt.pivot = new Vector2(1, 0.5f);
            saveRt.sizeDelta = new Vector2(94, 26);
            saveRt.anchoredPosition = new Vector2(-8, 0);
        }

        // ---------------------------------------------------------------- voice tab

        private void BuildVoiceTab(GameObject page)
        {
            // left pane: search + filters + voice list
            var leftPane = UiFactory.CreatePanel(page.transform, "VoiceListPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1);
            var lrt = leftPane.rectTransform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = new Vector2(0, 1);
            lrt.pivot = new Vector2(0, 0.5f);
            lrt.sizeDelta = new Vector2(252, 0);
            lrt.anchoredPosition = Vector2.zero;

            var search = UiFactory.CreateInputField(leftPane.transform, "Search", "Search voices...",
                new UnityEngine.Events.UnityAction<string>(OnSearchChanged));
            var searchRt = UiFactory.Rect(search.gameObject);
            searchRt.anchorMin = new Vector2(0, 1);
            searchRt.anchorMax = new Vector2(1, 1);
            searchRt.pivot = new Vector2(0.5f, 1);
            searchRt.sizeDelta = Vector2.zero;
            searchRt.offsetMin = new Vector2(8, -34);
            searchRt.offsetMax = new Vector2(-36, -8);

            var clearBtn = UiFactory.CreateButton(leftPane.transform, "SearchClear", "X",
                () => { search.text = ""; }, fontSize: 10, bold: true,
                bgColor: UiColors.BgInset, textColor: UiColors.TextMuted);
            var clearRt = UiFactory.Rect(clearBtn.gameObject);
            clearRt.anchorMin = new Vector2(1, 1);
            clearRt.anchorMax = new Vector2(1, 1);
            clearRt.pivot = new Vector2(1, 1);
            clearRt.sizeDelta = new Vector2(24, 26);
            clearRt.anchoredPosition = new Vector2(-8, -8);

            // filter row
            var filterGo = UiFactory.CreateObject("Filters", leftPane.transform);
            var filterRt = UiFactory.Rect(filterGo);
            filterRt.anchorMin = new Vector2(0, 1);
            filterRt.anchorMax = new Vector2(1, 1);
            filterRt.pivot = new Vector2(0.5f, 1);
            filterRt.sizeDelta = new Vector2(-16, 24);
            filterRt.anchoredPosition = new Vector2(0, -38);
            var filterHlg = filterGo.AddComponent<HorizontalLayoutGroup>();
            filterHlg.spacing = 4;
            filterHlg.childForceExpandWidth = true;
            filterHlg.childForceExpandHeight = true;
            filterHlg.childControlWidth = true;
            filterHlg.childControlHeight = true;

            var filterNames = new[] { "ALL", "FAV", "FEMALE", "MALE" };
            _filterButtons = new Button[filterNames.Length];
            for (int i = 0; i < filterNames.Length; i++)
            {
                int idx = i;
                var btn = UiFactory.CreateButton(filterGo.transform, "Filter_" + filterNames[i],
                    filterNames[i], () => SetVoiceFilter((VoiceFilter)idx),
                    fontSize: 8, bold: true);
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1;
                _filterButtons[i] = btn;
            }
            RefreshFilterButtons();

            // scrollable list
            _voiceScroll = UiFactory.CreateScrollView(leftPane.transform, "VoiceList",
                out _voiceListContent, spacing: 2f, padding: new RectOffset(6, 6, 4, 4),
                addScrollbar: true);
            UiFactory.Fill(_voiceScroll.gameObject, 6, 6, 6, 68);

            // right pane: selected voice details + playback controls
            var rightPane = UiFactory.CreatePanel(page.transform, "VoiceDetailPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1);
            var rrt = rightPane.rectTransform;
            rrt.anchorMin = Vector2.zero;
            rrt.anchorMax = Vector2.one;
            rrt.offsetMin = new Vector2(262, 0);
            rrt.offsetMax = Vector2.zero;

            var vlg = rightPane.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 5;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var defaultsCaption = UiFactory.CreateLabel(rightPane.transform, "DefaultsCaption",
                "PLAYBACK DEFAULTS", 9, UiColors.TextSecondary,
                TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(defaultsCaption.gameObject, preferredHeight: 14);

            var autoToggle = UiFactory.CreateToggleRow(rightPane.transform, "AutoAssign",
                "AUTO-ASSIGN PLAYER VOICES", _config.AutoAssignVoices,
                new UnityEngine.Events.UnityAction<bool>(val =>
                {
                    _config.AutoAssignVoices = val;
                    MarkDirty();
                }));
            AddLayout(autoToggle.gameObject, preferredHeight: 22);

            var autoSub = UiFactory.CreateLabel(rightPane.transform, "AutoAssignSub",
                "Assigns a stable voice to players without an override.", 8,
                UiColors.TextMuted, TextAlignmentOptions.Left);
            autoSub.enableWordWrapping = true;
            AddLayout(autoSub.gameObject, preferredHeight: 24);

            _speedSlider = UiFactory.CreateSliderRow(rightPane.transform, "SpeedRow",
                "Speed (0.50-2.00x)",
                0.5f, 2f, _config.Speed,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.Speed = val;
                    MarkDirty();
                }),
                f => $"{f:0.00}x", resetValue: 1.0f);
            AddLayout(_speedSlider.Slider.transform.parent.gameObject, preferredHeight: 34);

            _volumeSlider = UiFactory.CreateSliderRow(rightPane.transform, "VolumeRow",
                "Master volume (0.00-10.00)",
                0f, 10f, _config.Volume,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.Volume = val;
                    MarkDirty();
                }),
                f => f.ToString("0.00"), resetValue: 3.0f);
            AddLayout(_volumeSlider.Slider.transform.parent.gameObject, preferredHeight: 34);

            var sep = UiFactory.CreateBar(rightPane.transform, "Sep", UiColors.BorderSubtle);
            AddLayout(sep.gameObject, preferredHeight: 1);

            var selCaption = UiFactory.CreateLabel(rightPane.transform, "SelCaption", "SELECTED VOICE",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(selCaption.gameObject, preferredHeight: 14);

            _selNameLabel = UiFactory.CreateLabel(rightPane.transform, "SelName", "-",
                15, UiColors.HudGreen, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(_selNameLabel.gameObject, preferredHeight: 21);

            _selMetaLabel = UiFactory.CreateLabel(rightPane.transform, "SelMeta", "-",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left);
            AddLayout(_selMetaLabel.gameObject, preferredHeight: 14);

            // favourite toggle for the currently selected voice
            var favBtn = UiFactory.CreateButton(rightPane.transform, "FavVoice", "ADD TO FAVORITES",
                () => ToggleFavorite(_config.SelectedVoice), fontSize: 10, bold: true,
                bgColor: UiColors.BgInset, textColor: UiColors.TextSecondary);
            AddLayout(favBtn.gameObject, preferredHeight: 24);
            _favVoiceLabel = favBtn.GetComponentInChildren<TextMeshProUGUI>();

            RebuildVoiceList(false);
            RefreshSelectedVoiceDetails();
        }

        private void OnSearchChanged(string text)
        {
            _searchText = text ?? "";
            RebuildVoiceList(false);
        }

        private void SetVoiceFilter(VoiceFilter filter)
        {
            _voiceFilter = filter;
            RefreshFilterButtons();
            RebuildVoiceList(false);
        }

        private void RefreshFilterButtons()
        {
            if (_filterButtons == null) return;
            for (int i = 0; i < _filterButtons.Length; i++)
            {
                bool active = (int)_voiceFilter == i;
                var btn = _filterButtons[i];
                var cb = btn.colors;
                // green selection tint for active state; purple is reserved for primary actions
                cb.normalColor = active ? UiColors.SelectionBg : UiColors.BgInset;
                cb.selectedColor = cb.normalColor;
                btn.colors = cb;
                var tmp = btn.GetComponentInChildren<TextMeshProUGUI>();
                if (tmp != null)
                    tmp.color = active ? UiColors.HudGreen : UiColors.TextSecondary;
            }
        }

        private void RebuildVoiceList(bool preserveScroll)
        {
            float scrollPos = preserveScroll && _voiceScroll != null
                ? _voiceScroll.verticalNormalizedPosition : 1f;

            foreach (Transform child in _voiceListContent)
                Object.Destroy(child.gameObject);
            _voiceRows.Clear();

            string search = (_searchText ?? "").Trim().ToLowerInvariant();
            var voices = VoiceMetadata.All.Where(v =>
            {
                switch (_voiceFilter)
                {
                    case VoiceFilter.Favorites:
                        if (!_config.FavoriteVoices.Contains(v.Id)) return false;
                        break;
                    case VoiceFilter.Female:
                        if (v.Gender != "F") return false;
                        break;
                    case VoiceFilter.Male:
                        if (v.Gender != "M") return false;
                        break;
                }
                if (search.Length > 0)
                {
                    bool match = (v.Name != null && v.Name.ToLowerInvariant().Contains(search)) ||
                                 (v.Id != null && v.Id.ToLowerInvariant().Contains(search));
                    if (!match) return false;
                }
                return true;
            }).ToList();

            if (voices.Count == 0)
            {
                var empty = UiFactory.CreateLabel(_voiceListContent, "Empty",
                    "No voices match the current filter.", 10, UiColors.TextMuted,
                    TextAlignmentOptions.Center);
                AddLayout(empty.gameObject, preferredHeight: 40);
            }

            foreach (var voice in voices)
                BuildVoiceRow(voice);

            RefreshVoiceRowHighlights();

            if (preserveScroll)
            {
                Canvas.ForceUpdateCanvases();
                _voiceScroll.verticalNormalizedPosition = scrollPos;
            }
        }

        private void BuildVoiceRow(VoiceInfo voice)
        {
            bool isFav = _config.FavoriteVoices.Contains(voice.Id);

            var rowGo = UiFactory.CreateObject("Voice_" + voice.Id, _voiceListContent,
                typeof(Image), typeof(Button));
            AddLayout(rowGo, preferredHeight: 30);
            var rowImg = rowGo.GetComponent<Image>();
            var rowBtn = rowGo.GetComponent<Button>();
            rowBtn.targetGraphic = rowImg;
            var cb = rowBtn.colors;
            cb.normalColor = Color.clear;
            cb.highlightedColor = UiColors.HoverBg;
            cb.pressedColor = UiColors.HudGreenDim;
            cb.fadeDuration = 0.08f;
            rowBtn.colors = cb;
            string voiceId = voice.Id;
            rowBtn.onClick.AddListener(new UnityEngine.Events.UnityAction(() => SelectVoice(voiceId)));

            // Lay out row children with explicit anchors so the favourite/name/preview
            // columns can never drift or clip outside the scroll viewport, regardless
            // of nested layout-group rebuild quirks.
            const float StarWidth = 22f;
            const float PreviewWidth = 24f;

            // Procedural favorite glyph keeps filled/outline state independent of font coverage.
            var starBtn = UiFactory.CreateButton(rowGo.transform, "Fav", "",
                () => ToggleFavorite(voiceId), bgColor: Color.clear);
            var starCb = starBtn.colors;
            starCb.normalColor = Color.clear;
            starCb.highlightedColor = new Color(1f, 1f, 1f, 0.08f);
            starCb.pressedColor = new Color(1f, 1f, 1f, 0.15f);
            starBtn.colors = starCb;
            var starRt = UiFactory.Rect(starBtn.gameObject);
            starRt.anchorMin = new Vector2(0, 0);
            starRt.anchorMax = new Vector2(0, 1);
            starRt.pivot = new Vector2(0, 0.5f);
            starRt.sizeDelta = new Vector2(StarWidth, 0);
            starRt.anchoredPosition = new Vector2(2, 0);
            var favoriteGo = UiFactory.CreateObject("Icon", starBtn.transform, typeof(RawImage));
            var favoriteRt = UiFactory.Rect(favoriteGo);
            favoriteRt.anchorMin = new Vector2(0.5f, 0.5f);
            favoriteRt.anchorMax = new Vector2(0.5f, 0.5f);
            favoriteRt.pivot = new Vector2(0.5f, 0.5f);
            favoriteRt.sizeDelta = new Vector2(14, 14);
            favoriteRt.anchoredPosition = Vector2.zero;
            var favoriteIcon = favoriteGo.GetComponent<RawImage>();
            favoriteIcon.texture = TextureFactory.CreateFavoriteTexture(isFav);
            favoriteIcon.color = isFav ? UiColors.HudAmber : UiColors.TextMuted;
            favoriteIcon.raycastTarget = false;

            // name + metadata (ellipsis-truncated on the right within its own rect)
            var metaColor = UiColors.TextSecondary.ToHex();
            var nameTmp = UiFactory.CreateLabel(rowGo.transform, "Name",
                $"<b>{voice.Name}</b>  <color=#{metaColor}>{voice.Id} · {voice.Gender}</color>",
                12, UiColors.TextPrimary, TextAlignmentOptions.Left);
            nameTmp.enableWordWrapping = false;
            nameTmp.text = $"<b>{voice.Name}</b>";
            nameTmp.overflowMode = TextOverflowModes.Ellipsis;
            var nameRt = UiFactory.Rect(nameTmp.gameObject);
            nameRt.anchorMin = Vector2.zero;
            nameRt.anchorMax = Vector2.one;
            nameRt.offsetMin = new Vector2(StarWidth + 6, 0);
            nameRt.offsetMax = new Vector2(-(PreviewWidth + 6), 0);

            // per-voice preview button (speaker glyph: ">" read as drill-down, not playback)
            var prevBtn = UiFactory.CreateButton(rowGo.transform, "Preview", "",
                () => Preview(voiceId), fontSize: 12, bold: true,
                bgColor: Color.clear, textColor: UiColors.TextSecondary);
            var prevCb = prevBtn.colors;
            prevCb.normalColor = Color.clear;
            prevCb.highlightedColor = new Color(1f, 1f, 1f, 0.08f);
            prevCb.pressedColor = new Color(1f, 1f, 1f, 0.15f);
            prevBtn.colors = prevCb;
            var prevRt = UiFactory.Rect(prevBtn.gameObject);
            prevRt.anchorMin = new Vector2(1, 0);
            prevRt.anchorMax = new Vector2(1, 1);
            prevRt.pivot = new Vector2(1, 0.5f);
            prevRt.sizeDelta = new Vector2(PreviewWidth, 0);
            prevRt.anchoredPosition = new Vector2(-2, 0);

            var iconGo = UiFactory.CreateObject("Icon", prevBtn.transform, typeof(RawImage));
            var iconRt = UiFactory.Rect(iconGo);
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
            iconRt.sizeDelta = new Vector2(12, 12);
            iconRt.anchoredPosition = Vector2.zero;
            var icon = iconGo.GetComponent<RawImage>();
            icon.texture = TextureFactory.CreateSpeakerTexture();
            icon.color = UiColors.TextSecondary;
            icon.raycastTarget = false;

            _voiceRows.Add(new VoiceRowRefs
            {
                VoiceId = voice.Id,
                Background = rowImg,
                Button = rowBtn,
                FavoriteIcon = favoriteIcon
            });
        }

        private void SelectVoice(string voiceId)
        {
            _config.SelectedVoice = voiceId;
            MarkDirty();
            RefreshVoiceRowHighlights();
            RefreshSelectedVoiceDetails();
        }

        private void ToggleFavorite(string voiceId)
        {
            if (string.IsNullOrEmpty(voiceId)) return;
            if (_config.FavoriteVoices.Contains(voiceId))
                _config.FavoriteVoices.Remove(voiceId);
            else
                _config.FavoriteVoices.Add(voiceId);
            MarkDirty();

            if (_voiceFilter == VoiceFilter.Favorites)
            {
                RebuildVoiceList(true);
            }
            else
            {
                foreach (var row in _voiceRows)
                {
                    if (row.VoiceId == voiceId && row.FavoriteIcon != null)
                    {
                        bool favorite = _config.FavoriteVoices.Contains(voiceId);
                        row.FavoriteIcon.texture = TextureFactory.CreateFavoriteTexture(favorite);
                        row.FavoriteIcon.color = favorite ? UiColors.HudAmber : UiColors.TextMuted;
                    }
                }
            }
            RefreshSelectedVoiceDetails();
        }

        private void RefreshVoiceRowHighlights()
        {
            foreach (var row in _voiceRows)
            {
                bool selected = row.VoiceId == _config.SelectedVoice;
                var cb = row.Button.colors;
                cb.normalColor = selected ? UiColors.SelectionBg : Color.clear;
                cb.selectedColor = cb.normalColor;
                row.Button.colors = cb;
            }
        }

        private void RefreshSelectedVoiceDetails()
        {
            var voice = VoiceMetadata.All.Find(v => v.Id == _config.SelectedVoice);
            if (voice == null)
            {
                _selNameLabel.text = _config.SelectedVoice ?? "-";
                _selMetaLabel.text = "custom voice";
            }
            else
            {
                _selNameLabel.text = voice.Name;
                string gender = voice.Gender == "F" ? "FEMALE" : voice.Gender == "M" ? "MALE" : voice.Gender;
                _selMetaLabel.text = $"{voice.Id} · {gender}";
            }

            if (_favVoiceLabel != null)
            {
                bool isFav = _config.FavoriteVoices.Contains(_config.SelectedVoice);
                _favVoiceLabel.text = isFav ? "REMOVE FROM FAVORITES" : "ADD TO FAVORITES";
                _favVoiceLabel.color = isFav ? UiColors.HudAmber : UiColors.TextSecondary;
            }
        }

        // ---------------------------------------------------------------- radio tab

        private void BuildRadioTab(GameObject page)
        {
            var pane = UiFactory.CreatePanel(page.transform, "RadioPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1);
            UiFactory.Fill(pane.gameObject, 0, 0, 0, 0);

            var vlg = pane.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(16, 16, 14, 14);
            vlg.spacing = 7;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var presetCaption = UiFactory.CreateLabel(pane.transform, "PresetCaption", "PRESETS",
                10, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(presetCaption.gameObject, preferredHeight: 14);
            _customPresetLabel = UiFactory.CreateLabel(presetCaption.transform, "Custom", "CUSTOM",
                8, UiColors.HudAmber, TextAlignmentOptions.Right, FontStyles.Bold);
            var customRt = UiFactory.Rect(_customPresetLabel.gameObject);
            customRt.anchorMin = new Vector2(1, 0);
            customRt.anchorMax = Vector2.one;
            customRt.pivot = new Vector2(1, 0.5f);
            customRt.sizeDelta = new Vector2(64, 0);
            customRt.anchoredPosition = Vector2.zero;

            var presetRow = UiFactory.CreateObject("PresetRow", pane.transform);
            AddLayout(presetRow, preferredHeight: 46);
            var presetHlg = presetRow.AddComponent<HorizontalLayoutGroup>();
            presetHlg.spacing = 6;
            presetHlg.childForceExpandWidth = true;
            presetHlg.childForceExpandHeight = true;
            presetHlg.childControlWidth = true;
            presetHlg.childControlHeight = true;

            AddPresetCard(presetRow.transform, "CLEAN", "NO FX", RadioPreset.Clean);
            AddPresetCard(presetRow.transform, "FIELD RADIO", "CLEAR", RadioPreset.FieldRadio);
            AddPresetCard(presetRow.transform, "DAMAGED", "DEGRADED", RadioPreset.Damaged);
            AddPresetCard(presetRow.transform, "DEEP STATIC", "BARELY AUDIBLE", RadioPreset.DeepStatic);

            _qualitySlider = UiFactory.CreateSliderRow(pane.transform, "QualityRow", "Signal quality (0-1)",
                0f, 1f, _config.SignalQuality,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.SignalQuality = val;
                    _config.RadioEffect = UiPresentationPolicy.RadioEnabledForDepth(_config.DspDepth);
                    MarkDirty();
                    RefreshPresetHighlight();
                }),
                f => f.ToString("0.00"));
            ConstrainWidth(pane.transform, _qualitySlider.Slider.transform.parent.gameObject, 0.72f, 36);

            _depthSlider = UiFactory.CreateSliderRow(pane.transform, "DepthRow", "DSP depth (0-1)",
                0f, 1f, _config.DspDepth,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.DspDepth = val;
                    _config.RadioEffect = UiPresentationPolicy.RadioEnabledForDepth(val);
                    MarkDirty();
                    RefreshPresetHighlight();
                }),
                f => f.ToString("0.00"));
            ConstrainWidth(pane.transform, _depthSlider.Slider.transform.parent.gameObject, 0.72f, 36);

            _squelchVolumeSlider = UiFactory.CreateSliderRow(pane.transform, "SquelchRow",
                "Squelch volume (0-1)",
                0f, 1f, _config.SquelchVolume,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.SquelchVolume = val;
                    MarkDirty();
                }),
                f => f.ToString("0.00"), resetValue: 1.0f);
            ConstrainWidth(pane.transform, _squelchVolumeSlider.Slider.transform.parent.gameObject, 0.72f, 36);

            var pathSep = UiFactory.CreateBar(pane.transform, "PathSep", UiColors.BorderSubtle);
            AddLayout(pathSep.gameObject, preferredHeight: 1);

            var pathCaption = UiFactory.CreateLabel(pane.transform, "PathCaption", "SIGNAL PATH",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(pathCaption.gameObject, preferredHeight: 14);

            var path = UiFactory.CreateLabel(pane.transform, "Path",
                "300 HZ HPF  >  AGC  >  SATURATION  >  3 KHZ LPF  >  CVSD",
                8, UiColors.TextPrimary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(path.gameObject, preferredHeight: 16);

            var pathHelp = UiFactory.CreateLabel(pane.transform, "PathHelp",
                "Signal quality controls noise, flutter, dropouts, and crackle. DSP depth mixes the processed signal with the clean voice.",
                8, UiColors.TextMuted, TextAlignmentOptions.Left);
            pathHelp.enableWordWrapping = true;
            AddLayout(pathHelp.gameObject, preferredHeight: 30);

            RefreshPresetHighlight();
        }

        private void AddPresetCard(Transform parent, string label, string desc, RadioPreset preset)
        {
            var go = UiFactory.CreateObject("Preset_" + label, parent, typeof(Image), typeof(Button));
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1;
            var img = go.GetComponent<Image>();
            img.sprite = TextureFactory.CreateFramedSprite(UiColors.BgInset, UiColors.BorderSubtle, 1);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.8f, 1f, 0.9f);
            cb.pressedColor = new Color(0.6f, 0.9f, 0.75f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            btn.onClick.AddListener(new UnityEngine.Events.UnityAction(() => ApplyRadioPreset(preset)));

            var nameTmp = UiFactory.CreateLabel(go.transform, "Name", label, 9,
                UiColors.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
            var nameRt = UiFactory.Rect(nameTmp.gameObject);
            nameRt.anchorMin = new Vector2(0, 0.5f);
            nameRt.anchorMax = new Vector2(1, 1);
            nameRt.offsetMin = new Vector2(2, 0);
            nameRt.offsetMax = new Vector2(-2, -2);
            nameTmp.enableWordWrapping = false;
            nameTmp.overflowMode = TextOverflowModes.Ellipsis;

            var descTmp = UiFactory.CreateLabel(go.transform, "Desc", desc, 7,
                UiColors.TextMuted, TextAlignmentOptions.Center);
            var descRt = UiFactory.Rect(descTmp.gameObject);
            descRt.anchorMin = new Vector2(0, 0);
            descRt.anchorMax = new Vector2(1, 0.5f);
            descRt.offsetMin = new Vector2(2, 2);
            descRt.offsetMax = new Vector2(-2, 0);
            descTmp.enableWordWrapping = false;
            descTmp.overflowMode = TextOverflowModes.Ellipsis;

            _presets.Add(new PresetRefs { Preset = preset, Background = img, Label = nameTmp });
        }

        private void ApplyRadioPreset(RadioPreset preset)
        {
            switch (preset)
            {
                case RadioPreset.Clean:
                    _config.RadioEffect = false;
                    _config.SignalQuality = 1.00f;
                    _config.DspDepth = 0.00f;
                    break;
                case RadioPreset.FieldRadio:
                    SetRadioValues(0.70f, 1.00f);
                    break;
                case RadioPreset.Damaged:
                    SetRadioValues(0.35f, 1.00f);
                    break;
                case RadioPreset.DeepStatic:
                    SetRadioValues(0.15f, 1.00f);
                    break;
            }
            _qualitySlider?.SetValue(_config.SignalQuality, false);
            _depthSlider?.SetValue(_config.DspDepth, false);
            MarkDirty();
            RefreshPresetHighlight();
        }

        private void SetRadioValues(float quality, float depth)
        {
            _config.RadioEffect = true;
            _config.SignalQuality = quality;
            _config.DspDepth = depth;
        }

        /// <summary>Highlights the preset card matching the current slider values;
        /// manual slider edits leave all cards unhighlighted (a "custom" state).</summary>
        private void RefreshPresetHighlight()
        {
            RadioPreset selected = UiPresentationPolicy.GetRadioPreset(
                _config.RadioEffect, _config.SignalQuality, _config.DspDepth);
            foreach (var p in _presets)
            {
                bool active = selected == p.Preset;
                p.Background.sprite = TextureFactory.CreateFramedSprite(
                    active ? UiColors.SelectionBg : UiColors.BgInset,
                    active ? UiColors.HudGreenDim : UiColors.BorderSubtle, 1);
                p.Label.color = active ? UiColors.HudGreen : UiColors.TextPrimary;
            }
            if (_customPresetLabel != null)
                _customPresetLabel.gameObject.SetActive(selected == RadioPreset.Custom);
        }

        // ---------------------------------------------------------------- players tab

        private void BuildPlayersTab(GameObject page)
        {
            // header: add-player-by-name row
            var headerRow = UiFactory.CreateObject("AddPlayerRow", page.transform);
            var headerRt = UiFactory.Rect(headerRow);
            headerRt.anchorMin = new Vector2(0, 1);
            headerRt.anchorMax = new Vector2(1, 1);
            headerRt.pivot = new Vector2(0.5f, 1);
            headerRt.sizeDelta = new Vector2(0, 28);
            headerRt.anchoredPosition = Vector2.zero;

            _playerNameInput = UiFactory.CreateInputField(headerRow.transform, "PlayerName",
                "Add player name...", null);
            var inputRt = UiFactory.Rect(_playerNameInput.gameObject);
            inputRt.anchorMin = new Vector2(0, 0);
            inputRt.anchorMax = new Vector2(1, 1);
            inputRt.offsetMin = Vector2.zero;
            inputRt.offsetMax = new Vector2(-88, 0);

            var muteBtn = UiFactory.CreateButton(headerRow.transform, "MutePlayerBtn", "MUTE",
                AddMutedPlayer, fontSize: 10, bold: true,
                bgColor: UiColors.BgInset, textColor: UiColors.HudAmber);
            var muteRt = UiFactory.Rect(muteBtn.gameObject);
            muteRt.anchorMin = new Vector2(1, 0);
            muteRt.anchorMax = new Vector2(1, 1);
            muteRt.pivot = new Vector2(1, 0.5f);
            muteRt.sizeDelta = new Vector2(80, 0);
            muteRt.anchoredPosition = Vector2.zero;

            // scrollable override list
            var scroll = UiFactory.CreateScrollView(page.transform, "PlayersList",
                out _playersContent, spacing: 4f, padding: new RectOffset(0, 0, 0, 0),
                addScrollbar: true);
            var scrollRt = UiFactory.Rect(scroll.gameObject);
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = Vector2.zero;
            scrollRt.offsetMax = new Vector2(0, -34);
            _playersScrollGo = scroll.gameObject;

            // centered empty state (separate from the scroll view so it can center
            // vertically in the page instead of stacking at the top of the content)
            var emptyGo = UiFactory.CreateObject("EmptyState", page.transform);
            var emptyRt = UiFactory.Rect(emptyGo);
            emptyRt.anchorMin = Vector2.zero;
            emptyRt.anchorMax = Vector2.one;
            emptyRt.offsetMin = Vector2.zero;
            emptyRt.offsetMax = new Vector2(0, -34);
            _playersEmptyGo = emptyGo;

            var emptyTitle = UiFactory.CreateLabel(emptyGo.transform, "Title",
                "NO PLAYER OVERRIDES", 13, UiColors.TextSecondary,
                TextAlignmentOptions.Center, FontStyles.Bold);
            var titleRt = UiFactory.Rect(emptyTitle.gameObject);
            titleRt.anchorMin = new Vector2(0.5f, 0.5f);
            titleRt.anchorMax = new Vector2(0.5f, 0.5f);
            titleRt.pivot = new Vector2(0.5f, 1);
            titleRt.sizeDelta = new Vector2(400, 18);
            titleRt.anchoredPosition = new Vector2(0, 4);

            var emptyHint = UiFactory.CreateLabel(emptyGo.transform, "Hint",
                "Mute a player with the field above, or from the in-game chat overlay.\nPer-player voice and DSP overrides you configure will also appear here.",
                10, UiColors.TextMuted, TextAlignmentOptions.Center);
            emptyHint.enableWordWrapping = true;
            var hintRt = UiFactory.Rect(emptyHint.gameObject);
            hintRt.anchorMin = new Vector2(0.5f, 0.5f);
            hintRt.anchorMax = new Vector2(0.5f, 0.5f);
            hintRt.pivot = new Vector2(0.5f, 1);
            hintRt.sizeDelta = new Vector2(420, 30);
            hintRt.anchoredPosition = new Vector2(0, -18);

            RebuildPlayers();
        }

        private void AddMutedPlayer()
        {
            string name = (_playerNameInput != null ? _playerNameInput.text : "").Trim();
            if (name.Length == 0) return;
            if (!_config.BlacklistedPlayers.Contains(name))
            {
                _config.BlacklistedPlayers.Add(name);
                MarkDirty();
            }
            _playerNameInput.text = "";
            RebuildPlayers();
        }

        private void RemovePlayer(string player)
        {
            _config.BlacklistedPlayers.Remove(player);
            _config.PlayerVoiceOverrides.Remove(player);
            _config.PlayerDspOverrides.Remove(player);
            MarkDirty();
            RebuildPlayers();
        }

        private void RebuildPlayers()
        {
            foreach (Transform child in _playersContent)
                Object.Destroy(child.gameObject);

            var players = CollectConfiguredPlayers();
            bool empty = players.Count == 0;
            _playersEmptyGo.SetActive(empty);
            _playersScrollGo.SetActive(!empty);

            if (!empty)
                foreach (var player in players)
                    BuildPlayerRow(_playersContent, player);
        }

        private List<string> CollectConfiguredPlayers()
        {
            var set = new HashSet<string>();
            foreach (var p in _config.BlacklistedPlayers) set.Add(p);
            foreach (var kv in _config.PlayerVoiceOverrides) set.Add(kv.Key);
            foreach (var kv in _config.PlayerDspOverrides) set.Add(kv.Key);
            return set.OrderBy(p => p).ToList();
        }

        private void BuildPlayerRow(RectTransform content, string player)
        {
            var row = UiFactory.CreatePanel(content, "Player_" + player,
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1);
            AddLayout(row.gameObject, preferredHeight: 42);

            var nameTmp = UiFactory.CreateLabel(row.transform, "Name", player,
                12, UiColors.TextPrimary, TextAlignmentOptions.Left, FontStyles.Bold);
            var nameRt = UiFactory.Rect(nameTmp.gameObject);
            nameRt.anchorMin = new Vector2(0, 0.5f);
            nameRt.anchorMax = new Vector2(1, 1);
            nameRt.offsetMin = new Vector2(10, 0);
            nameRt.offsetMax = new Vector2(-38, -2);

            var parts = new List<string>();
            var secHex = UiColors.TextSecondary.ToHex();
            if (_config.PlayerVoiceOverrides.TryGetValue(player, out var voiceOverride) &&
                !string.IsNullOrEmpty(voiceOverride))
                parts.Add($"<color=#{secHex}>VOICE</color> <color=#{UiColors.HudGreen.ToHex()}>{voiceOverride}</color>");
            if (_config.PlayerDspOverrides.TryGetValue(player, out var dsp) && dsp != null)
                parts.Add($"<color=#{secHex}>DSP</color> <color=#{UiColors.HudAmber.ToHex()}>CUSTOM</color>");
            if (_config.BlacklistedPlayers.Contains(player))
                parts.Add($"<color=#{UiColors.HudRed.ToHex()}>MUTED</color>");
            if (parts.Count == 0)
                parts.Add($"<color=#{secHex}>configured</color>");

            var metaTmp = UiFactory.CreateLabel(row.transform, "Meta", string.Join("   ", parts),
                10, UiColors.TextSecondary, TextAlignmentOptions.Left);
            var metaRt = UiFactory.Rect(metaTmp.gameObject);
            metaRt.anchorMin = new Vector2(0, 0);
            metaRt.anchorMax = new Vector2(1, 0.5f);
            metaRt.offsetMin = new Vector2(10, 2);
            metaRt.offsetMax = new Vector2(-38, 0);

            // remove clears every override for this player
            string captured = player;
            var removeBtn = UiFactory.CreateButton(row.transform, "Remove", "X",
                () => RemovePlayer(captured), fontSize: 10, bold: true,
                bgColor: Color.clear, textColor: UiColors.TextMuted);
            var removeRt = UiFactory.Rect(removeBtn.gameObject);
            removeRt.anchorMin = new Vector2(1, 0.5f);
            removeRt.anchorMax = new Vector2(1, 0.5f);
            removeRt.pivot = new Vector2(1, 0.5f);
            removeRt.sizeDelta = new Vector2(24, 24);
            removeRt.anchoredPosition = new Vector2(-6, 0);
        }

        // ---------------------------------------------------------------- overlay tab

        private void BuildOverlayTab(GameObject page)
        {
            var pane = UiFactory.CreatePanel(page.transform, "OverlayPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1);
            UiFactory.Fill(pane.gameObject, 0, 0, 0, 0);

            var vlg = pane.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(16, 16, 14, 14);
            vlg.spacing = 8;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var overlayToggle = UiFactory.CreateToggleRow(pane.transform, "ChatOverlay",
                "CHAT OVERLAY", _config.ChatOverlayEnabled,
                new UnityEngine.Events.UnityAction<bool>(val =>
                {
                    _config.ChatOverlayEnabled = val;
                    _onChatToggle?.Invoke(val);
                    MarkDirty();
                }));
            AddLayout(overlayToggle.gameObject, preferredHeight: 22);

            var overlaySub = UiFactory.CreateLabel(pane.transform, "ChatOverlaySub",
                "Shows incoming chat messages in the cockpit HUD.", 9,
                UiColors.TextMuted, TextAlignmentOptions.Left);
            AddLayout(overlaySub.gameObject, preferredHeight: 12);

            var scaleSlider = UiFactory.CreateSliderRow(pane.transform, "UiScaleRow", "UI scale",
                0.5f, 2f, _config.UiScale,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.UiScale = val;
                    ApplyUiScale(val);
                    MarkDirty();
                }),
                f => $"x{f:0.00}");
            ConstrainWidth(pane.transform, scaleSlider.Slider.transform.parent.gameObject, 0.65f, 44);

            var scaleSub = UiFactory.CreateLabel(pane.transform, "UiScaleSub",
                "Applies immediately and is stored in the config.", 9,
                UiColors.TextMuted, TextAlignmentOptions.Left);
            AddLayout(scaleSub.gameObject, preferredHeight: 12);

            var spacer = UiFactory.CreateObject("Spacer", pane.transform);
            spacer.AddComponent<LayoutElement>().flexibleHeight = 1;
        }

        private void ApplyUiScale(float scale)
        {
            if (_panelRt != null)
            {
                float s = Mathf.Clamp(scale, 0.5f, 2f);
                _panelRt.localScale = new Vector3(s, s, 1f);
            }
        }

        // ---------------------------------------------------------------- shared

        private static LayoutElement AddLayout(GameObject go, float preferredHeight = -1f)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (preferredHeight >= 0f)
                le.preferredHeight = preferredHeight;
            return le;
        }

        /// <summary>Wraps a control in a horizontal row that occupies only a fraction of the
        /// parent width, keeping slider columns consistent across tabs.</summary>
        private static void ConstrainWidth(Transform parent, GameObject child, float fraction, float height)
        {
            var row = UiFactory.CreateObject(child.name + "_C", parent);
            AddLayout(row, preferredHeight: height);
            var hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 0;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            child.transform.SetParent(row.transform, false);
            var childLe = child.GetComponent<LayoutElement>() ?? child.AddComponent<LayoutElement>();
            childLe.flexibleWidth = fraction;
            var spacer = UiFactory.CreateObject("Spacer", row.transform);
            spacer.AddComponent<LayoutElement>().flexibleWidth = 1f - fraction;
        }

        private void SelectTab(Tab tab)
        {
            _currentTab = tab;
            for (int i = 0; i < _pages.Length; i++)
            {
                bool active = i == (int)tab;
                _pages[i].SetActive(active);
                if (_tabLabels[i] != null)
                    _tabLabels[i].color = active ? UiColors.HudGreen : UiColors.TextSecondary;
                if (_tabUnderlines[i] != null)
                    _tabUnderlines[i].SetActive(active);
            }
        }

        private void Preview(string voiceId)
        {
            _previewCallback?.Invoke(voiceId,
                UiPresentationPolicy.RadioOverride(_previewMode));
        }

        private void SaveConfig()
        {
            _config.Save();
            _dirty = false;
            RefreshFooterStatus();
        }

        private void MarkDirty()
        {
            _dirty = true;
            RefreshFooterStatus();
        }

        private void RefreshFooterStatus()
        {
            if (_footerStatus == null) return;
            if (_dirty)
            {
                _footerStatus.text = "UNSAVED CHANGES";
                _footerStatus.color = UiColors.HudAmber;
            }
            else
            {
                _footerStatus.text = "";
                _footerStatus.color = UiColors.TextMuted;
            }

            // SAVE is only meaningful when there is something to save
            if (_saveButton != null)
                _saveButton.interactable = _dirty;
            if (_saveLabel != null)
                _saveLabel.color = _dirty ? UiColors.HudGreen : UiColors.TextMuted;
        }

        // ---------------------------------------------------------------- public api

        public bool IsVisible => _visible;

        public bool ContainsMouse(Vector2 screenPoint)
        {
            if (!_visible || _root == null || _panelRt == null)
                return false;
            return RectTransformUtility.RectangleContainsScreenPoint(_panelRt, screenPoint, null);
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

        public void Destroy()
        {
            if (Active == this)
                Active = null;
            if (_root != null)
                Object.Destroy(_root);
        }
    }
}
