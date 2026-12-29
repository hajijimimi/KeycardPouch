using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KeycardPouch
{
    internal static class PouchMapsUi
    {
        // Grid ids are built by the server as <prefix><index + 0x10>.
        private const string GridIdPrefix = "6a1f0c0e0a11a000000000";

        // Index 13 ("Other"/"其他") is the start of the non-map filler pages.
        // Auto-fill only targets the specific-map pages before this index.
        internal const int SpecificMapCount = 14;

        private static readonly string[] EnglishMapTitles =
        {
            "Factory", "Customs", "Woods", "Shoreline", "Interchange", "Reserve",
            "Lighthouse", "Streets", "The Lab", "Ground Zero", "Labyrinth", "Terminal", "Icebreaker", "Other",
            "Other 2", "Other 3", "Other 4", "Other 5",
        };

        private static readonly string[] ChineseMapTitles =
        {
            "工厂", "海关", "森林", "海岸线", "立交桥", "储备站",
            "灯塔", "街区", "实验室", "中心区", "迷宫", "航站", "破冰船", "其他",
            "其他2", "其他3", "其他4", "其他5",
        };

        // The saved grid names/IDs stay language-neutral; only the rendered labels follow
        // EFT's current language, so a profile created under one edition works in the other.
        internal static string[] MapTitles => PouchLocalization.IsChinese ? ChineseMapTitles : EnglishMapTitles;

        public static void Apply(ContainedGridsView view, CompoundItem item, GridView[] grids)
        {
            if (view == null || item == null || grids == null || grids.Length == 0)
            {
                return;
            }

            if (item.StringTemplateId != Plugin.PouchTemplateId)
            {
                return;
            }

            try
            {
                var layout = view.GetComponent<PouchMapsView>();
                if (layout == null)
                {
                    layout = view.gameObject.AddComponent<PouchMapsView>();
                }

                layout.Build(item, grids);
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("KeycardPouch grid layout failed: " + exception);
            }
        }

        public static int ResolveMapIndex(string gridId, int fallback)
        {
            if (!string.IsNullOrEmpty(gridId)
                && gridId.StartsWith(GridIdPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var suffix = gridId.Substring(GridIdPrefix.Length);
                if (suffix.Length == 2
                    && int.TryParse(suffix, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
                {
                    var index = raw - 0x10;
                    if (index >= 0 && index < MapTitles.Length)
                    {
                        return index;
                    }
                }
            }

            return fallback >= 0 && fallback < MapTitles.Length ? fallback : -1;
        }
    }

    /// <summary>
    /// Replaces the game's horizontal grid row with a map selector and one shared 5x6 (30-cell) grid.
    /// The selector sits on top and the grid directly below it, and the pouch slot reserves
    /// the content height so the secure-container row moves down instead of being covered.
    /// </summary>
    internal sealed class PouchMapsView : MonoBehaviour
    {
        public PouchMapsView(IntPtr pointer) : base(pointer)
        {
        }

        private sealed class MapButton
        {
            public int GridIndex;
            public int Count;
            public int Capacity;
            public string Title;
            public Image Background;
            public TextMeshProUGUI Label;
            public TextMeshProUGUI Arrow;
        }

        private const float SelectorWidth = 315f;
        private const int SelectorColumns = 2;
        private const float SelectorPaddingY = 2f;
        private const float SelectorSpacingY = 2f;
        private const float GridGap = 10f;
        private const float GridWidth = 5f * 63f + 1f;
        private const float GridHeight = 6f * 63f + 1f;
        private const float SlotHeaderAndPadding = 20f;
        private const float CellWidth = 153f;
        private const float CellHeight = 22f;

        // Inline container views sit to the right of the 125x125 slot icon.
        private const float InlineOffsetX = 135f;
        private const float InlineOffsetY = 0f;

        private static readonly Color ActiveBackground = new Color32(49, 63, 80, 255);
        private static readonly Color FilledBackground = new Color32(27, 35, 45, 245);
        private static readonly Color EmptyBackground = new Color32(18, 22, 28, 235);

        private readonly List<MapButton> _buttons = new List<MapButton>();
        private GameObject _autoFillObject;
        private RectTransform _layoutRoot;
        private LayoutElement _layoutElement;
        private RectTransform _selector;
        private RectTransform _gridHolder;
        private SlotView _slotView;
        private LayoutElement _slotElement;
        private GridView[] _grids;
        private CompoundItem _pouch;
        private TMP_FontAsset _font;
        private int _selectedIndex;
        private bool _gridVisible;
        private bool _inline;
        private float _nextCountRefresh;

        // Two columns. MapTitles (the maps + Other/Other 2-Other 5) plus one Auto-Fill Keys button.
        private static int SelectorRows =>
            (PouchMapsUi.MapTitles.Length + 1 + SelectorColumns - 1) / SelectorColumns;

        private static float SelectorHeight =>
            SelectorPaddingY + SelectorRows * CellHeight + (SelectorRows - 1) * SelectorSpacingY;

        private static float ContentWidth => Mathf.Max(SelectorWidth, GridWidth);
        private static float ContentHeight => SelectorHeight + GridGap + GridHeight;

        // Collapsing the grid shrinks the whole block so the secure container moves up.
        private float CurrentHeight => _gridVisible ? ContentHeight : SelectorHeight;

        public void Build(CompoundItem pouch, GridView[] grids)
        {
            EnsureUi();
            var window = GetComponentInParent<GridWindow>();
            _slotView = GetComponentInParent<SlotView>();
            _slotElement = null;
            _inline = window == null && _slotView != null;
            _pouch = pouch;
            _grids = grids;
            PouchRaidJournal.Observe(_pouch, true);

            var valid = new List<GridView>();
            foreach (var grid in grids)
            {
                if (grid == null || grid.Grid == null) continue;
                grid.transform.SetParent(_gridHolder, false);
                PrepareGrid(grid);
                valid.Add(grid);
            }

            foreach (var button in _buttons)
            {
                if (button.Background != null) DestroyImmediate(button.Background.gameObject);
            }
            _buttons.Clear();

            for (var i = 0; i < grids.Length; i++)
            {
                if (grids[i] == null || grids[i].Grid == null) continue;
                CreateButton(i, grids[i]);
            }

            EnsureAutoFillButton();

            _selectedIndex = ClampSelection(_selectedIndex, grids);
            if (_selectedIndex < 0) _selectedIndex = FindFirstWithItems(grids);
            if (_selectedIndex < 0 && valid.Count > 0) _selectedIndex = Array.IndexOf(grids, valid[0]);
            // The pouch opens collapsed every time; clicking a map row expands its grid.
            _gridVisible = false;

            ApplyState(grids);
            UpdateNonSelectorChildren();
            Arrange();
            HideUntrackedGrids();

            if (window != null) window.CorrectPosition();

            Plugin.Log.LogInfo(
                $"KeycardPouch grid switched to the map selector: {valid.Count} map grids, selected={_selectedIndex}, "
                + $"{(window != null ? "window" : "inline")} mode, selector={_selector.rect.size}, "
                + $"grid area={_gridHolder.rect.size}, root size={((RectTransform)transform).rect.size}");

            DumpHierarchy();
        }

        private void EnsureUi()
        {
            if (_layoutRoot != null) return;

            // The template arranges its grids horizontally. Disable that group and fitter.
            foreach (var group in GetComponents<LayoutGroup>()) group.enabled = false;
            foreach (var fitter in GetComponents<ContentSizeFitter>()) fitter.enabled = false;

            // The slot's horizontal group also lays out this view; place it manually instead.
            var rootElement = GetComponent<LayoutElement>();
            if (rootElement == null) rootElement = gameObject.AddComponent<LayoutElement>();
            rootElement.ignoreLayout = true;

            var layoutObject = new GameObject("PouchLayout");
            layoutObject.AddComponent<RectTransform>();
            layoutObject.transform.SetParent(transform, false);
            _layoutRoot = (RectTransform)layoutObject.transform;
            _layoutRoot.anchorMin = new Vector2(0f, 1f);
            _layoutRoot.anchorMax = new Vector2(0f, 1f);
            _layoutRoot.pivot = new Vector2(0f, 1f);
            _layoutRoot.anchoredPosition = Vector2.zero;
            _layoutRoot.sizeDelta = new Vector2(ContentWidth, ContentHeight);

            var layoutElement = layoutObject.AddComponent<LayoutElement>();
            layoutElement.ignoreLayout = true;
            layoutElement.preferredWidth = ContentWidth;
            layoutElement.preferredHeight = ContentHeight;
            _layoutElement = layoutElement;

            var selectorObject = new GameObject("MapSelector");
            selectorObject.AddComponent<RectTransform>();
            selectorObject.AddComponent<Image>();
            selectorObject.transform.SetParent(_layoutRoot, false);
            _selector = (RectTransform)selectorObject.transform;
            _selector.anchorMin = new Vector2(0f, 1f);
            _selector.anchorMax = new Vector2(0f, 1f);
            _selector.pivot = new Vector2(0f, 1f);
            _selector.anchoredPosition = Vector2.zero;
            _selector.sizeDelta = new Vector2(SelectorWidth, SelectorHeight);

            var background = selectorObject.GetComponent<Image>();
            background.color = new Color32(10, 13, 17, 235);
            background.raycastTarget = false;

            var layout = selectorObject.AddComponent<GridLayoutGroup>();
            layout.cellSize = new Vector2(CellWidth, CellHeight);
            layout.spacing = new Vector2(3f, SelectorSpacingY);
            layout.padding = new RectOffset(3, 3, 1, 1);
            layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = SelectorColumns;
            layout.childAlignment = TextAnchor.UpperLeft;

            var holderObject = new GameObject("MapGrid");
            holderObject.AddComponent<RectTransform>();
            holderObject.transform.SetParent(_layoutRoot, false);
            _gridHolder = (RectTransform)holderObject.transform;
            _gridHolder.anchorMin = new Vector2(0f, 1f);
            _gridHolder.anchorMax = new Vector2(0f, 1f);
            _gridHolder.pivot = new Vector2(0f, 1f);
            _gridHolder.anchoredPosition = new Vector2(0f, -(SelectorHeight + GridGap));
            _gridHolder.sizeDelta = new Vector2(GridWidth, GridHeight);
        }

        private void Arrange()
        {
            if (_layoutRoot == null) return;

            var layoutSize = new Vector2(ContentWidth, CurrentHeight);
            if (_layoutRoot.sizeDelta != layoutSize) _layoutRoot.sizeDelta = layoutSize;

            var layoutElement = _layoutElement;
            if (layoutElement != null && !Mathf.Approximately(layoutElement.preferredHeight, layoutSize.y))
            {
                layoutElement.preferredHeight = layoutSize.y;
            }

            if (_selector.anchoredPosition != Vector2.zero) _selector.anchoredPosition = Vector2.zero;

            var gridPosition = new Vector2(0f, -(SelectorHeight + GridGap));
            if (_gridHolder.anchoredPosition != gridPosition) _gridHolder.anchoredPosition = gridPosition;

            var rootRect = (RectTransform)transform;
            if (_inline)
            {
                var topLeft = new Vector2(0f, 1f);
                if (rootRect.anchorMin != topLeft) rootRect.anchorMin = topLeft;
                if (rootRect.anchorMax != topLeft) rootRect.anchorMax = topLeft;
                if (rootRect.pivot != topLeft) rootRect.pivot = topLeft;

                var slotOffset = new Vector2(InlineOffsetX, InlineOffsetY);
                if (rootRect.anchoredPosition != slotOffset) rootRect.anchoredPosition = slotOffset;

                // This view owns its rect in the slot, so shrink it on collapse as well.
                if (rootRect.sizeDelta != layoutSize) rootRect.sizeDelta = layoutSize;
            }
            else if (rootRect.sizeDelta.x < layoutSize.x || rootRect.sizeDelta.y < layoutSize.y)
            {
                rootRect.sizeDelta = new Vector2(
                    Mathf.Max(rootRect.sizeDelta.x, layoutSize.x),
                    Mathf.Max(rootRect.sizeDelta.y, layoutSize.y));
            }

            ReserveSlotSpace(layoutSize.y);

            var selected = SelectedGrid();
            if (selected != null)
            {
                var rect = (RectTransform)selected.transform;
                if (rect.anchoredPosition != Vector2.zero) rect.anchoredPosition = Vector2.zero;
                if (rect.localScale != Vector3.one) rect.localScale = Vector3.one;
            }
        }

        private void ReserveSlotSpace(float contentHeight)
        {
            if (_slotElement == null && _slotView != null)
            {
                _slotElement = _slotView.GetComponent<LayoutElement>();
                if (_slotElement == null) _slotElement = _slotView.gameObject.AddComponent<LayoutElement>();
            }

            if (_slotElement == null) return;

            var needed = contentHeight + SlotHeaderAndPadding;
            if (Mathf.Approximately(_slotElement.preferredHeight, needed)
                && Mathf.Approximately(_slotElement.minHeight, needed))
            {
                return;
            }

            _slotElement.preferredHeight = needed;
            _slotElement.minHeight = needed;
            _slotElement.flexibleHeight = 0f;

            if (_slotElement.transform.parent is RectTransform parent)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(parent);
            }
        }

        private GridView SelectedGrid()
        {
            var grids = _grids;
            if (grids == null || _selectedIndex < 0 || _selectedIndex >= grids.Length) return null;
            return grids[_selectedIndex];
        }

        private void CreateButton(int gridIndex, GridView gridView)
        {
            var grid = gridView.Grid;
            var mapIndex = PouchMapsUi.ResolveMapIndex(grid.ID, gridIndex);
            var title = mapIndex >= 0 ? PouchMapsUi.MapTitles[mapIndex] : PouchLocalization.T("网格 ", "Grid ") + (gridIndex + 1);
            var count = grid.Items.Count();
            var capacity = grid.GridWidth * grid.GridHeight;

            var buttonObject = new GameObject("Map_" + title);
            buttonObject.AddComponent<RectTransform>();
            buttonObject.AddComponent<Image>();
            buttonObject.transform.SetParent(_selector, false);

            var image = buttonObject.GetComponent<Image>();
            image.color = count > 0 ? FilledBackground : EmptyBackground;
            image.raycastTarget = true;

            var button = buttonObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            var captured = gridIndex;
            button.onClick.AddListener(() => OnMapClicked(captured));

            var labelObject = new GameObject("Label");
            labelObject.AddComponent<RectTransform>();
            labelObject.transform.SetParent(buttonObject.transform, false);
            var labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(5f, 0f);
            labelRect.offsetMax = new Vector2(-15f, 0f);

            var label = labelObject.AddComponent<TextMeshProUGUI>();
            ConfigureText(label);
            label.fontSize = 12f;
            label.text = title + " " + count + "/" + capacity;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.color = count > 0 ? new Color32(222, 228, 235, 255) : new Color32(150, 159, 170, 255);

            var arrowObject = new GameObject("Arrow");
            arrowObject.AddComponent<RectTransform>();
            arrowObject.transform.SetParent(buttonObject.transform, false);
            var arrowRect = (RectTransform)arrowObject.transform;
            arrowRect.anchorMin = new Vector2(1f, 0f);
            arrowRect.anchorMax = new Vector2(1f, 1f);
            arrowRect.pivot = new Vector2(1f, 0.5f);
            arrowRect.sizeDelta = new Vector2(13f, 0f);
            arrowRect.anchoredPosition = new Vector2(-2f, 0f);

            var arrow = arrowObject.AddComponent<TextMeshProUGUI>();
            ConfigureText(arrow);
            arrow.fontSize = 12f;
            arrow.text = string.Empty;
            arrow.alignment = TextAlignmentOptions.Center;

            _buttons.Add(new MapButton
            {
                GridIndex = gridIndex,
                Count = count,
                Capacity = capacity,
                Title = title,
                Background = image,
                Label = label,
                Arrow = arrow,
            });
        }

        // The pouch item itself is unclickable on purpose (to stop insurance/loss duplication),
        // so the auto-fill has to be a real UI button in the map selector, not only item right-click.
        private void EnsureAutoFillButton()
        {
            if (_autoFillObject == null)
            {
                var buttonObject = new GameObject("PouchAutoFillButton");
                buttonObject.AddComponent<RectTransform>();
                buttonObject.transform.SetParent(_selector, false);

                var image = buttonObject.AddComponent<Image>();
                image.color = new Color32(57, 78, 99, 255);
                image.raycastTarget = true;

                var button = buttonObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() =>
                {
                    var context = _slotView != null ? _slotView.ItemUiContext : null;
                    PouchAutoFill.Start(context ?? ItemUiContext.Instance);
                });

                var labelObject = new GameObject("Label");
                labelObject.AddComponent<RectTransform>();
                labelObject.transform.SetParent(buttonObject.transform, false);
                var labelRect = (RectTransform)labelObject.transform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = new Vector2(5f, 0f);
                labelRect.offsetMax = new Vector2(-5f, 0f);

                var label = labelObject.AddComponent<TextMeshProUGUI>();
                ConfigureText(label);
                label.fontSize = 12f;
                label.text = PouchLocalization.T("一键填入钥匙", "Auto-Fill Keys");
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.color = new Color32(241, 211, 132, 255);

                _autoFillObject = buttonObject;
            }

            // GridLayoutGroup orders children by sibling index: keep this below every map row.
            _autoFillObject.transform.SetAsLastSibling();
        }

        private static void PrepareGrid(GridView gridView)
        {
            var rect = (RectTransform)gridView.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;

            // The game resizes grids to their cell size; owners of the map grid use that size too.
            var grid = gridView.Grid;
            if (grid != null && (rect.sizeDelta.x < 1f || rect.sizeDelta.y < 1f))
            {
                rect.sizeDelta = new Vector2(grid.GridWidth * 63f + 1f, grid.GridHeight * 63f + 1f);
            }
        }

        private void OnMapClicked(int gridIndex)
        {
            if (gridIndex == _selectedIndex)
            {
                _gridVisible = !_gridVisible;
            }
            else
            {
                _selectedIndex = gridIndex;
                _gridVisible = true;
            }

            ApplyState(_grids);
            Arrange();
        }

        private void ApplyState(GridView[] grids)
        {
            if (_gridHolder != null && _gridHolder.gameObject.activeSelf != _gridVisible)
            {
                _gridHolder.gameObject.SetActive(_gridVisible);
            }

            if (grids != null)
            {
                for (var i = 0; i < grids.Length; i++)
                {
                    if (grids[i] == null) continue;
                    grids[i].gameObject.SetActive(_gridVisible && i == _selectedIndex);
                }
            }

            foreach (var button in _buttons)
            {
                var active = button.GridIndex == _selectedIndex;
                button.Background.color = active
                    ? ActiveBackground
                    : button.Count > 0 ? FilledBackground : EmptyBackground;
                button.Label.color = active
                    ? new Color32(240, 244, 248, 255)
                    : button.Count > 0 ? new Color32(222, 228, 235, 255) : new Color32(150, 159, 170, 255);
                button.Arrow.text = active ? (_gridVisible ? "-" : "+") : string.Empty;
                button.Arrow.color = active ? new Color32(200, 214, 228, 255) : new Color32(120, 130, 140, 255);
            }
        }

        private int FindFirstWithItems(GridView[] grids)
        {
            for (var i = 0; i < grids.Length; i++)
            {
                if (grids[i] != null && grids[i].Grid != null && grids[i].Grid.Items.Any()) return i;
            }
            return -1;
        }

        private static int ClampSelection(int index, GridView[] grids)
        {
            return index >= 0 && index < grids.Length && grids[index] != null && grids[index].Grid != null
                ? index
                : -1;
        }

        private void Update()
        {
            // Records only while in a raid. The journal tracks the pouch's current keys,
            // including manual drags and the one-click auto-fill path.
            PouchRaidJournal.Observe(_pouch);

            if (_grids == null || Time.unscaledTime < _nextCountRefresh) return;
            _nextCountRefresh = Time.unscaledTime + 0.5f;

            var changed = false;
            foreach (var button in _buttons)
            {
                if (button.GridIndex < 0 || button.GridIndex >= _grids.Length) continue;
                var grid = _grids[button.GridIndex];
                if (grid == null || grid.Grid == null) continue;

                var count = grid.Grid.Items.Count();
                if (count == button.Count) continue;

                button.Count = count;
                button.Label.text = button.Title + " " + count + "/" + button.Capacity;
                changed = true;
            }

            if (changed) ApplyState(_grids);
        }

        private void OnDestroy()
        {
            // Catch a key that was moved in just before the inventory window closed.
            try
            {
                PouchRaidJournal.Observe(_pouch, true);
            }
            catch
            {
                // The game may already be tearing down the raid inventory.
            }
        }

        // Some container layouts reposition or rescale grids after Show; keep the arrangement stable.
        private void LateUpdate()
        {
            if (_grids == null) return;
            Arrange();
        }

        private void UpdateNonSelectorChildren()
        {
            foreach (RectTransform child in transform)
            {
                if (child == _layoutRoot || child == _selector || child == _gridHolder) continue;
                var element = child.GetComponent<LayoutElement>();
                if (element == null) element = child.gameObject.AddComponent<LayoutElement>();
                element.ignoreLayout = true;
            }
        }

        private void HideUntrackedGrids()
        {
            if (_grids == null) return;
            foreach (var view in GetComponentsInChildren<GridView>(true))
            {
                if (view == null || _grids.Contains(view)) continue;
                if (view.transform.parent != transform) continue;
                view.gameObject.SetActive(false);
            }
        }

        private void DumpHierarchy()
        {
            var builder = new StringBuilder();
            builder.AppendLine("KeycardPouch runtime hierarchy:");

            var current = (RectTransform)transform;
            for (var i = 0; i < 6 && current != null; i++)
            {
                AppendRect(builder, i, current);
                current = current.parent as RectTransform;
            }

            builder.AppendLine("Root children:");
            foreach (RectTransform child in transform)
            {
                AppendRect(builder, 1, child);
            }

            builder.AppendLine("Grids:");
            if (_grids != null)
            {
                for (var i = 0; i < _grids.Length; i++)
                {
                    if (_grids[i] == null) continue;
                    AppendRect(builder, 2, (RectTransform)_grids[i].transform);
                }
            }

            var slot = GetComponentInParent<SlotView>();
            if (slot != null)
            {
                builder.AppendLine("Slot:");
                var slotRect = (RectTransform)slot.transform;
                AppendRect(builder, 3, slotRect);
                var parentGroup = slot.transform.parent != null
                    ? slot.transform.parent.GetComponent<LayoutGroup>()
                    : null;
                builder.Append("Slot parent layout=" + (parentGroup != null ? parentGroup.GetType().Name : "none"));
                builder.AppendLine(", slot children:");
                foreach (RectTransform child in slot.transform)
                {
                    AppendRect(builder, 4, child);
                }
            }

            Plugin.Log.LogInfo(builder.ToString());
        }

        private static void AppendRect(StringBuilder builder, int depth, RectTransform rect)
        {
            var components = new List<string>();
            foreach (var component in rect.GetComponents<Component>())
            {
                if (component == null) continue;
                var type = component.GetType();
                if (type == typeof(RectTransform) || type == typeof(Transform) || type == typeof(CanvasRenderer)) continue;
                if (component is TMP_Text text)
                {
                    components.Add("TMP:'" + text.text + "'");
                    continue;
                }
                if (type == typeof(Image) || type == typeof(Button)) continue;
                components.Add(type.Name);
            }

            builder.Append(' ', depth * 2)
                .Append(rect.name)
                .Append(" size=").Append(rect.rect.size)
                .Append(" delta=").Append(rect.sizeDelta)
                .Append(" pos=").Append(rect.anchoredPosition)
                .Append(" anchor=").Append(rect.anchorMin).Append('/').Append(rect.anchorMax)
                .Append(" scale=").Append(rect.localScale)
                .Append(" lossy=").Append(rect.lossyScale)
                .Append(" active=").Append(rect.gameObject.activeSelf)
                .Append(" comps=[").Append(string.Join(",", components)).Append(']')
                .AppendLine();
        }

        private TMP_FontAsset FindFont()
        {
            foreach (var text in GetComponentsInParent<TextMeshProUGUI>(true))
                if (text.font != null) return text.font;
            foreach (var text in GetComponentsInChildren<TextMeshProUGUI>(true))
                if (text.font != null) return text.font;
            return TMP_Settings.defaultFontAsset;
        }

        private void ConfigureText(TMP_Text text)
        {
            if (_font == null) _font = FindFont();
            text.font = _font;
            text.fontSize = 12f;
            text.color = Color.white;
            text.raycastTarget = false;
            text.richText = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
        }
    }
}
