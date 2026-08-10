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
        private const float PanelHeight = 660f;
        private const float HeaderHeight = 40f;
        private const float TabBarHeight = 34f;
        private const float FooterHeight = 44f;

        private enum Tab { Voice = 0, Radio = 1, Players = 2, Overlay = 3 }
        private enum VoiceFilter { All, Favorites, Female, Male }

        private readonly AppConfig _config;
        private readonly System.Action<string, bool?> _previewCallback;
        private readonly System.Action<bool> _onChatToggle;

        private bool _visible = true;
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
        private readonly List<PresetRefs> _presets = new List<PresetRefs>();

        // players tab
        private RectTransform _playersContent;
        private GameObject _playersScrollGo;
        private GameObject _playersEmptyGo;
        private TMP_InputField _playerNameInput;

        // footer
        private TextMeshProUGUI _footerStatus;
        private Button _saveButton;
        private TextMeshProUGUI _saveLabel;
        private TextMeshProUGUI _testLabel;

        private class VoiceRowRefs
        {
            public string VoiceId;
            public Image Background;
            public Button Button;
            public TextMeshProUGUI StarLabel;
        }

        private class PresetRefs
        {
            public float Quality;
            public float Depth;
            public RawImage Background;
            public TextMeshProUGUI Label;
        }

        public SettingsPanel(AppConfig config, System.Action<string, bool?> previewCallback,
            System.Action<bool> onChatToggle = null)
        {
            _config = config;
            _previewCallback = previewCallback;
            _onChatToggle = onChatToggle;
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
            var panelImg = UiFactory.CreatePanelRaw(_root.transform, "Panel", UiColors.BgPanel, UiColors.BorderPanel, 2f);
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
                15, UiColors.HudGreen, TextAlignmentOptions.Left, FontStyles.Bold);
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
            dotRt.anchoredPosition = new Vector2(-84, 0);
            var dot = dotGo.GetComponent<RawImage>();
            dot.texture = TextureFactory.CreateCircleTexture(8);
            dot.color = UiColors.HudGreen;
            dot.raycastTarget = false;

            var status = UiFactory.CreateLabel(headerGo.transform, "Status", "READY",
                9, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            var statusRt = UiFactory.Rect(status.gameObject);
            statusRt.anchorMin = new Vector2(1, 0);
            statusRt.anchorMax = new Vector2(1, 1);
            statusRt.pivot = new Vector2(1, 0.5f);
            statusRt.sizeDelta = new Vector2(36, 0);
            statusRt.anchoredPosition = new Vector2(-44, 0);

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

                _tabLabels[i] = UiFactory.CreateLabel(go.transform, "Label", names[i], 11,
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

            _footerStatus = UiFactory.CreateLabel(footerGo.transform, "StatusLabel", "",
                11, UiColors.HudGreen, TextAlignmentOptions.Left, FontStyles.Bold);
            var statusRt = UiFactory.Rect(_footerStatus.gameObject);
            statusRt.anchorMin = new Vector2(0, 0);
            statusRt.anchorMax = new Vector2(0, 1);
            statusRt.pivot = new Vector2(0, 0.5f);
            statusRt.sizeDelta = new Vector2(240, 0);
            statusRt.anchoredPosition = new Vector2(14, 0);

            var testBtn = UiFactory.CreateButton(footerGo.transform, "TestVoiceBtn", "TEST VOICE",
                () => Preview(_config.SelectedVoice, _currentTab == Tab.Radio ? (bool?)true : null),
                fontSize: 11, bold: true, bgColor: UiColors.BgPanelRaised);
            _testLabel = testBtn.GetComponentInChildren<TextMeshProUGUI>();
            var testRt = UiFactory.Rect(testBtn.gameObject);
            testRt.anchorMin = new Vector2(1, 0.5f);
            testRt.anchorMax = new Vector2(1, 0.5f);
            testRt.pivot = new Vector2(1, 0.5f);
            testRt.sizeDelta = new Vector2(104, 26);
            testRt.anchoredPosition = new Vector2(-104, 0);

            var saveBtn = UiFactory.CreateButton(footerGo.transform, "SaveBtn", "SAVE",
                SaveConfig, fontSize: 11, bold: true,
                bgColor: UiColors.BorderPanel, textColor: UiColors.HudGreen);
            _saveButton = saveBtn;
            _saveLabel = saveBtn.GetComponentInChildren<TextMeshProUGUI>();
            var saveRt = UiFactory.Rect(saveBtn.gameObject);
            saveRt.anchorMin = new Vector2(1, 0.5f);
            saveRt.anchorMax = new Vector2(1, 0.5f);
            saveRt.pivot = new Vector2(1, 0.5f);
            saveRt.sizeDelta = new Vector2(84, 26);
            saveRt.anchoredPosition = new Vector2(-12, 0);
        }

        // ---------------------------------------------------------------- voice tab

        private void BuildVoiceTab(GameObject page)
        {
            // left pane: search + filters + voice list
            var leftPane = UiFactory.CreatePanelRaw(page.transform, "VoiceListPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1f);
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
            searchRt.sizeDelta = new Vector2(-16, 26);
            searchRt.anchoredPosition = new Vector2(0, -8);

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

            var filterNames = new[] { "ALL", "FAV", "F", "M" };
            _filterButtons = new Button[filterNames.Length];
            for (int i = 0; i < filterNames.Length; i++)
            {
                int idx = i;
                var btn = UiFactory.CreateButton(filterGo.transform, "Filter_" + filterNames[i],
                    filterNames[i], () => SetVoiceFilter((VoiceFilter)idx),
                    fontSize: 9, bold: true);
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
            var rightPane = UiFactory.CreatePanelRaw(page.transform, "VoiceDetailPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1f);
            var rrt = rightPane.rectTransform;
            rrt.anchorMin = Vector2.zero;
            rrt.anchorMax = Vector2.one;
            rrt.offsetMin = new Vector2(262, 0);
            rrt.offsetMax = Vector2.zero;

            var vlg = rightPane.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 12, 12);
            vlg.spacing = 6;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var selCaption = UiFactory.CreateLabel(rightPane.transform, "SelCaption", "SELECTED VOICE",
                10, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(selCaption.gameObject, preferredHeight: 14);

            _selNameLabel = UiFactory.CreateLabel(rightPane.transform, "SelName", "-",
                18, UiColors.HudGreen, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(_selNameLabel.gameObject, preferredHeight: 24);

            _selMetaLabel = UiFactory.CreateLabel(rightPane.transform, "SelMeta", "-",
                10, UiColors.TextSecondary, TextAlignmentOptions.Left);
            AddLayout(_selMetaLabel.gameObject, preferredHeight: 14);

            var sep = UiFactory.CreateBar(rightPane.transform, "Sep", UiColors.BorderSubtle);
            AddLayout(sep.gameObject, preferredHeight: 1);

            var autoToggle = UiFactory.CreateToggleRow(rightPane.transform, "AutoAssign",
                "AUTO-ASSIGN VOICES", _config.AutoAssignVoices,
                new UnityEngine.Events.UnityAction<bool>(val =>
                {
                    _config.AutoAssignVoices = val;
                    MarkDirty();
                }));
            AddLayout(autoToggle.gameObject, preferredHeight: 22);

            _speedSlider = UiFactory.CreateSliderRow(rightPane.transform, "SpeedRow", "Speed",
                0.5f, 2f, _config.Speed,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.Speed = val;
                    MarkDirty();
                }),
                f => $"x{f:0.00}");
            AddLayout(_speedSlider.Slider.transform.parent.gameObject, preferredHeight: 32);

            _volumeSlider = UiFactory.CreateSliderRow(rightPane.transform, "VolumeRow", "Volume",
                0f, 10f, _config.Volume,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.Volume = val;
                    MarkDirty();
                }),
                f => f.ToString("0.00"));
            AddLayout(_volumeSlider.Slider.transform.parent.gameObject, preferredHeight: 32);

            // Preview buttons: excluded from the pane's VerticalLayoutGroup and
            // anchored to the pane bottom directly. The flexible-spacer approach
            // proved unreliable here; explicit anchors cannot be misdistributed.
            var previewRow = UiFactory.CreateObject("PreviewRow", rightPane.transform);
            previewRow.AddComponent<LayoutElement>().ignoreLayout = true;
            var previewRt = UiFactory.Rect(previewRow);
            previewRt.anchorMin = new Vector2(0, 0);
            previewRt.anchorMax = new Vector2(1, 0);
            previewRt.pivot = new Vector2(0.5f, 0);
            previewRt.sizeDelta = new Vector2(-28, 30);
            previewRt.anchoredPosition = new Vector2(0, 12);
            var previewHlg = previewRow.AddComponent<HorizontalLayoutGroup>();
            previewHlg.spacing = 8;
            previewHlg.childForceExpandWidth = true;
            previewHlg.childForceExpandHeight = true;
            previewHlg.childControlWidth = true;
            previewHlg.childControlHeight = true;

            var cleanBtn = UiFactory.CreateButton(previewRow.transform, "PreviewClean", "PREVIEW CLEAN",
                () => Preview(_config.SelectedVoice, false), fontSize: 10, bold: true,
                bgColor: UiColors.BgInset);
            cleanBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            var radioBtn = UiFactory.CreateButton(previewRow.transform, "PreviewRadio", "PREVIEW RADIO",
                () => Preview(_config.SelectedVoice, true), fontSize: 10, bold: true,
                bgColor: UiColors.BgInset);
            radioBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;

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
                cb.normalColor = active ? UiColors.BorderPanel : UiColors.BgInset;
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

            // favorite toggle (ASCII star for TMP font safety)
            var starBtn = UiFactory.CreateButton(rowGo.transform, "Fav", "*",
                () => ToggleFavorite(voiceId), fontSize: 15, bold: true,
                bgColor: Color.clear,
                textColor: isFav ? UiColors.HudAmber : UiColors.TextMuted);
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
            var starLabel = starBtn.GetComponentInChildren<TextMeshProUGUI>();

            // name + metadata (ellipsis-truncated on the right within its own rect)
            var metaColor = UiColors.TextSecondary.ToHex();
            var nameTmp = UiFactory.CreateLabel(rowGo.transform, "Name",
                $"<b>{voice.Name}</b>  <color=#{metaColor}>{voice.Id} · {voice.Gender}</color>",
                12, UiColors.TextPrimary, TextAlignmentOptions.Left);
            nameTmp.enableWordWrapping = false;
            nameTmp.overflowMode = TextOverflowModes.Ellipsis;
            var nameRt = UiFactory.Rect(nameTmp.gameObject);
            nameRt.anchorMin = Vector2.zero;
            nameRt.anchorMax = Vector2.one;
            nameRt.offsetMin = new Vector2(StarWidth + 6, 0);
            nameRt.offsetMax = new Vector2(-(PreviewWidth + 6), 0);

            // per-voice preview button
            var prevBtn = UiFactory.CreateButton(rowGo.transform, "Preview", ">",
                () => Preview(voiceId, null), fontSize: 12, bold: true,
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

            _voiceRows.Add(new VoiceRowRefs
            {
                VoiceId = voice.Id,
                Background = rowImg,
                Button = rowBtn,
                StarLabel = starLabel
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
                    if (row.VoiceId == voiceId && row.StarLabel != null)
                        row.StarLabel.color = _config.FavoriteVoices.Contains(voiceId)
                            ? UiColors.HudAmber : UiColors.TextMuted;
                }
            }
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
        }

        // ---------------------------------------------------------------- radio tab

        private void BuildRadioTab(GameObject page)
        {
            var pane = UiFactory.CreatePanelRaw(page.transform, "RadioPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1f);
            UiFactory.Fill(pane.gameObject, 0, 0, 0, 0);

            var vlg = pane.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(16, 16, 14, 14);
            vlg.spacing = 8;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var radioToggle = UiFactory.CreateToggleRow(pane.transform, "RadioEffect",
                "RADIO EFFECT", _config.RadioEffect,
                new UnityEngine.Events.UnityAction<bool>(val =>
                {
                    _config.RadioEffect = val;
                    MarkDirty();
                }));
            AddLayout(radioToggle.gameObject, preferredHeight: 22);

            var presetCaption = UiFactory.CreateLabel(pane.transform, "PresetCaption", "PRESETS",
                10, UiColors.TextSecondary, TextAlignmentOptions.Left, FontStyles.Bold);
            AddLayout(presetCaption.gameObject, preferredHeight: 14);

            var presetRow = UiFactory.CreateObject("PresetRow", pane.transform);
            AddLayout(presetRow, preferredHeight: 26);
            var presetHlg = presetRow.AddComponent<HorizontalLayoutGroup>();
            presetHlg.spacing = 6;
            presetHlg.childForceExpandWidth = true;
            presetHlg.childForceExpandHeight = true;
            presetHlg.childControlWidth = true;
            presetHlg.childControlHeight = true;

            AddPresetButton(presetRow.transform, "CLEAN", 1.0f, 0.0f);
            AddPresetButton(presetRow.transform, "FIELD RADIO", 0.70f, 1.0f);
            AddPresetButton(presetRow.transform, "DAMAGED", 0.35f, 1.0f);
            AddPresetButton(presetRow.transform, "DEEP STATIC", 0.15f, 1.0f);

            _qualitySlider = UiFactory.CreateSliderRow(pane.transform, "QualityRow", "Signal quality",
                0f, 1f, _config.SignalQuality,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.SignalQuality = val;
                    MarkDirty();
                }),
                f => f.ToString("0.00"));
            AddLayout(_qualitySlider.Slider.transform.parent.gameObject, preferredHeight: 32);

            _depthSlider = UiFactory.CreateSliderRow(pane.transform, "DepthRow", "DSP depth",
                0f, 1f, _config.DspDepth,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.DspDepth = val;
                    MarkDirty();
                }),
                f => f.ToString("0.00"));
            AddLayout(_depthSlider.Slider.transform.parent.gameObject, preferredHeight: 32);

            var spacer = UiFactory.CreateObject("Spacer", pane.transform);
            spacer.AddComponent<LayoutElement>().flexibleHeight = 1;

            var previewBtn = UiFactory.CreateButton(pane.transform, "PreviewRadio", "PREVIEW RADIO",
                () => Preview(_config.SelectedVoice, true), fontSize: 11, bold: true,
                bgColor: UiColors.BorderPanel, textColor: UiColors.HudGreen);
            AddLayout(previewBtn.gameObject, preferredHeight: 28);
        }

        private void AddPresetButton(Transform parent, string label, float quality, float depth)
        {
            var btn = UiFactory.CreateButton(parent, "Preset_" + label, label,
                () => ApplyRadioPreset(quality, depth), fontSize: 9, bold: true);
            btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
        }

        private void ApplyRadioPreset(float quality, float depth)
        {
            _config.SignalQuality = quality;
            _config.DspDepth = depth;
            _qualitySlider?.SetValue(quality, false);
            _depthSlider?.SetValue(depth, false);
            MarkDirty();
        }

        // ---------------------------------------------------------------- players tab

        private void BuildPlayersTab(GameObject page)
        {
            var scroll = UiFactory.CreateScrollView(page.transform, "PlayersList",
                out var content, spacing: 4f, padding: new RectOffset(0, 0, 0, 0),
                addScrollbar: true);
            UiFactory.Fill(scroll.gameObject, 0, 0, 0, 0);

            var players = CollectConfiguredPlayers();
            if (players.Count == 0)
            {
                var empty = UiFactory.CreateLabel(content, "EmptyState",
                    "No player overrides configured.\nMuted players and per-player voice / DSP overrides will appear here.",
                    11, UiColors.TextMuted, TextAlignmentOptions.Center);
                empty.enableWordWrapping = true;
                AddLayout(empty.gameObject, preferredHeight: 80);
                return;
            }

            foreach (var player in players)
                BuildPlayerRow(content, player);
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
            var row = UiFactory.CreatePanelRaw(content, "Player_" + player,
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1f);
            AddLayout(row.gameObject, preferredHeight: 42);

            var nameTmp = UiFactory.CreateLabel(row.transform, "Name", player,
                12, UiColors.TextPrimary, TextAlignmentOptions.Left, FontStyles.Bold);
            var nameRt = UiFactory.Rect(nameTmp.gameObject);
            nameRt.anchorMin = new Vector2(0, 0.5f);
            nameRt.anchorMax = new Vector2(1, 1);
            nameRt.offsetMin = new Vector2(10, 0);
            nameRt.offsetMax = new Vector2(-10, -2);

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
            metaRt.offsetMax = new Vector2(-10, 0);
        }

        // ---------------------------------------------------------------- overlay tab

        private void BuildOverlayTab(GameObject page)
        {
            var pane = UiFactory.CreatePanelRaw(page.transform, "OverlayPane",
                UiColors.BgPanelRaised, UiColors.BorderSubtle, 1f);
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

            var scaleSlider = UiFactory.CreateSliderRow(pane.transform, "UiScaleRow", "UI scale",
                0.5f, 2f, _config.UiScale,
                new UnityEngine.Events.UnityAction<float>(val =>
                {
                    _config.UiScale = val;
                    ApplyUiScale(val);
                    MarkDirty();
                }),
                f => $"x{f:0.00}");
            AddLayout(scaleSlider.Slider.transform.parent.gameObject, preferredHeight: 32);

            var note = UiFactory.CreateLabel(pane.transform, "Note",
                "UI scale resizes this console immediately and is stored in the config. Chat overlay messages appear in the cockpit HUD when enabled.",
                10, UiColors.TextMuted, TextAlignmentOptions.Left);
            note.enableWordWrapping = true;
            AddLayout(note.gameObject, preferredHeight: 42);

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

        private void Preview(string voiceId, bool? radioOverride)
        {
            _previewCallback?.Invoke(voiceId, radioOverride);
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
                _footerStatus.text = "NO UNSAVED CHANGES";
                _footerStatus.color = UiColors.HudGreen;
            }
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
