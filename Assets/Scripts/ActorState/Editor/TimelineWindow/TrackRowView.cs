using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Group 또는 Track 한 줄. 왼쪽은 헤더(이름, 접기/펴기), 오른쪽은 Clip이 놓이는 레인.
/// </summary>
public class TrackRowView : VisualElement
{
    private const float IndentWidth = 14f;
    private const float HeaderPaddingLeft = 4f;

    private static readonly Color TreeLineColor = new Color(1f, 1f, 1f, 0.25f);

    private readonly TimelineWindow _window;
    private readonly VisualElement _header;
    private readonly Label _nameLabel;
    private readonly VisualElement _lane;
    private TextField _renameField;

    /// <summary>
    /// treeGuides는 길이가 depth인 배열이다.
    /// treeGuides[k]가 true면 k번째 들여쓰기 칸의 세로선을 아래 행까지 이어 그린다. (마지막 칸은 ├ / └ 연결선)
    /// </summary>
    public TrackRowView(TimelineWindow window, TimelineItem item, TrackGroup parentGroup, int depth, bool[] treeGuides)
    {
        _window = window;
        Item = item;
        ParentGroup = parentGroup;
        Depth = depth;

        AddToClassList("timeline-row");
        AddToClassList(item is TrackGroup ? "timeline-row--group" : "timeline-row--track");

        // 헤더
        _header = new VisualElement();
        _header.AddToClassList("timeline-row-header");
        _header.style.width = window.State.headerWidth;
        _header.style.paddingLeft = HeaderPaddingLeft + depth * IndentWidth;
        Add(_header);

        if (treeGuides.Length > 0)
        {
            var treeGuide = new VisualElement { pickingMode = PickingMode.Ignore };
            treeGuide.AddToClassList("timeline-tree-guide");
            treeGuide.style.width = HeaderPaddingLeft + depth * IndentWidth;
            treeGuide.generateVisualContent += context => DrawTreeGuide(context, treeGuide.contentRect, treeGuides);
            _header.Add(treeGuide);
        }

        if (item is TrackGroup group)
        {
            var foldout = new Label(group.Expanded ? "▼" : "▶");
            foldout.AddToClassList("timeline-foldout");
            foldout.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0)
                    return;

                evt.StopPropagation();
                _window.ToggleExpanded(group);
            });
            _header.Add(foldout);
        }

        _nameLabel = new Label(item.Name);
        _nameLabel.AddToClassList("timeline-row-name");
        _header.Add(_nameLabel);

        _header.Add(CreateToggle("L", "lock", "Lock: 하위 항목까지 편집 금지", item.Locked, () => _window.ToggleLock(item)));
        _header.Add(CreateToggle("M", "mute", "Mute: 하위 항목까지 동작 안 함", item.Muted, () => _window.ToggleMute(item)));
        _header.Add(CreateToggle("S", "solo", "Solo: Solo 항목이 있으면 Solo 항목만 동작", item.Solo, () => _window.ToggleSolo(item)));

        // 상위 Group 상태까지 반영한 결과로 표시
        EnableInClassList("locked", window.Data.IsLocked(item));
        EnableInClassList("inactive", !window.Data.IsActive(item));

        _header.RegisterCallback<PointerDownEvent>(OnHeaderPointerDown);
        _header.AddManipulator(new TrackRowDragManipulator(window, this));
        _header.AddManipulator(new ContextualMenuManipulator(BuildHeaderMenu));

        // 레인
        _lane = new VisualElement();
        _lane.AddToClassList("timeline-lane");
        Add(_lane);

        if (item is TrackData track)
        {
            foreach (ClipData clip in track.Clips)
            {
                if (clip == null)
                    continue;

                var clipView = new ClipView(window, track, clip);
                _lane.Add(clipView);
                window.RegisterClipView(clipView);
            }

            _lane.RegisterCallback<PointerDownEvent>(OnLanePointerDown);
            _lane.AddManipulator(new ContextualMenuManipulator(BuildLaneMenu));
        }
    }

    public TimelineItem Item { get; }

    /// <summary>
    /// 이 항목이 들어 있는 Group. 루트 항목이면 null.
    /// </summary>
    public TrackGroup ParentGroup { get; }

    public int Depth { get; }

    public bool IsRenaming => _renameField != null;

    /// <summary>
    /// depth 단계 항목의 헤더 내용이 시작하는 x 위치(헤더 왼쪽 기준).
    /// </summary>
    public static float GetIndentX(int depth)
    {
        return HeaderPaddingLeft + depth * IndentWidth;
    }

    /// <summary>
    /// 들여쓰기 칸마다 계층선을 그린다.
    /// 상위 칸: 형제가 더 있으면 │, 마지막 칸: 형제가 더 있으면 ├, 마지막 자식이면 └.
    /// </summary>
    private static void DrawTreeGuide(MeshGenerationContext context, Rect rect, bool[] treeGuides)
    {
        float height = rect.height;
        if (height <= 0f)
            return;

        float middle = Mathf.Round(height * 0.5f) + 0.5f;
        int lastColumn = treeGuides.Length - 1;

        Painter2D painter = context.painter2D;
        painter.lineWidth = 1f;
        painter.strokeColor = TreeLineColor;
        painter.BeginPath();

        for (int column = 0; column <= lastColumn; column++)
        {
            float x = Mathf.Round(HeaderPaddingLeft + column * IndentWidth + IndentWidth * 0.5f) + 0.5f;
            bool hasNextSibling = treeGuides[column];

            if (column < lastColumn)
            {
                if (hasNextSibling)
                {
                    painter.MoveTo(new Vector2(x, 0f));
                    painter.LineTo(new Vector2(x, height));
                }
                continue;
            }

            painter.MoveTo(new Vector2(x, 0f));
            painter.LineTo(new Vector2(x, hasNextSibling ? height : middle));
            painter.MoveTo(new Vector2(x, middle));
            painter.LineTo(new Vector2(x + IndentWidth * 0.5f, middle));
        }

        painter.Stroke();
    }

    private static Label CreateToggle(string text, string kind, string tooltip, bool isOn, Action onClick)
    {
        var toggle = new Label(text) { tooltip = tooltip };
        toggle.AddToClassList("timeline-toggle");
        toggle.AddToClassList($"timeline-toggle--{kind}");
        toggle.EnableInClassList("on", isOn);
        toggle.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.button != 0)
                return;

            evt.StopPropagation();
            onClick();
        });
        return toggle;
    }

    public void SetHeaderWidth(float width)
    {
        _header.style.width = width;
    }

    public void SetSelected(bool selected)
    {
        _header.EnableInClassList("selected", selected);
    }

    /// <summary>
    /// 그리는 순서를 정한다. 선택된 Clip이 가장 위(길이 조절 화살표가 가려지지 않게),
    /// 그 안에서는 시작 시간이 늦은 Clip이 위에 그려진다.
    /// </summary>
    public void SortClipViews()
    {
        if (_lane.childCount < 2)
            return;

        _lane.Sort((a, b) =>
        {
            var clipA = (ClipView)a;
            var clipB = (ClipView)b;
            bool selectedA = _window.IsSelected(clipA.Clip.Id);
            bool selectedB = _window.IsSelected(clipB.Clip.Id);
            if (selectedA != selectedB)
                return selectedA ? 1 : -1;

            return clipA.Clip.Start.CompareTo(clipB.Clip.Start);
        });
    }

    /// <summary>
    /// 헤더 이름을 TextField로 바꿔 바로 수정한다. Enter/포커스 해제 시 적용, Esc 시 취소.
    /// </summary>
    public void BeginRename()
    {
        if (_renameField != null || !_window.CanEdit(Item))
            return;

        _renameField = new TextField { value = Item.Name };
        _renameField.AddToClassList("timeline-rename-field");
        _nameLabel.style.display = DisplayStyle.None;
        _header.Insert(_header.IndexOf(_nameLabel) + 1, _renameField);

        _renameField.RegisterCallback<KeyDownEvent>(evt =>
        {
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                EndRename(true);
                evt.StopPropagation();
            }
            else if (evt.keyCode == KeyCode.Escape)
            {
                EndRename(false);
                evt.StopPropagation();
            }
        }, TrickleDown.TrickleDown);
        _renameField.RegisterCallback<FocusOutEvent>(_ => EndRename(true));

        TextField field = _renameField;
        field.schedule.Execute(() =>
        {
            field.Focus();
            field.SelectAll();
        });
    }

    private void EndRename(bool apply)
    {
        if (_renameField == null)
            return;

        // RemoveFromHierarchy 중 FocusOut으로 다시 호출되지 않도록 참조를 먼저 비운다.
        TextField field = _renameField;
        _renameField = null;
        string newName = field.value;
        field.RemoveFromHierarchy();
        _nameLabel.style.display = DisplayStyle.Flex;

        if (apply && !newName.IsNullOrWhiteSpace())
            _window.Rename(Item, newName.Trim());
    }

    private void OnHeaderPointerDown(PointerDownEvent evt)
    {
        if (_renameField != null)
            return;

        if (evt.button == 0)
        {
            if (evt.actionKey)
                _window.ToggleSelect(Item.Id);
            else if (evt.shiftKey)
                _window.SelectRange(Item.Id);
            else if (!_window.IsSelected(Item.Id) || !_window.CanStartRowDrag(this))
                _window.Select(Item.Id);
            // 이미 선택된 행을 그냥 누르면 여러 개 드래그를 위해 선택을 유지한다.
            // (드래그 없이 놓으면 TrackRowDragManipulator가 단일 선택으로 바꾼다.
            //  드래그할 수 없는 상태면 놓을 때 처리가 없으므로 바로 단일 선택한다)
        }
        else if (evt.button == 1 && !_window.IsSelected(Item.Id))
        {
            _window.Select(Item.Id);
        }

        if (evt.button == 0 && evt.clickCount == 2)
        {
            BeginRename();
            evt.StopPropagation();
        }
    }

    private void OnLanePointerDown(PointerDownEvent evt)
    {
        // Clip 위 클릭은 ClipView가 처리한다.
        // Ctrl(Cmd)/Shift 클릭은 영역 선택으로 기존 Clip 선택에 더할 수 있도록 선택을 바꾸지 않는다.
        if (evt.target == _lane && (evt.button == 0 || evt.button == 1) && !evt.actionKey && !evt.shiftKey)
            _window.Select(Item.Id);
    }

    private void BuildHeaderMenu(ContextualMenuPopulateEvent evt)
    {
        if (!_window.IsSelected(Item.Id))
            _window.Select(Item.Id);

        TimelineItem item = Item;
        if (item is TrackGroup group)
        {
            evt.menu.AppendAction("Add Track", _ => _window.AddTrack(group), _ => _window.GetEditStatus(group));
            evt.menu.AppendAction("Add Group", _ => _window.AddGroup(group), _ => _window.GetEditStatus(group));
        }
        else if (item is TrackData track)
        {
            _window.AppendAddClipMenu(evt.menu, track, _window.State.playheadTime);
        }

        evt.menu.AppendSeparator();
        evt.menu.AppendAction("Lock", _ => _window.ToggleLock(item), _ => item.Locked ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
        evt.menu.AppendAction("Mute", _ => _window.ToggleMute(item), _ => item.Muted ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
        evt.menu.AppendAction("Solo", _ => _window.ToggleSolo(item), _ => item.Solo ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);

        evt.menu.AppendSeparator();
        evt.menu.AppendAction("Rename", _ => BeginRename(), _ => _window.GetEditStatus(item));
        evt.menu.AppendAction("Delete", _ => _window.DeleteFromContextMenu(item), _ => _window.GetContextDeleteStatus(item));

        // 상위(빈 영역) 메뉴 항목이 섞이지 않도록 막는다.
        evt.StopPropagation();
    }

    private void BuildLaneMenu(ContextualMenuPopulateEvent evt)
    {
        if (!(Item is TrackData track))
            return;

        _window.Select(Item.Id);
        float time = _window.State.PixelToTime(evt.localMousePosition.x);
        _window.AppendAddClipMenu(evt.menu, track, time);
        evt.StopPropagation();
    }
}
