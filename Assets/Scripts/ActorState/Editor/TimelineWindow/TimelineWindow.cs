using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// State 타임라인 편집 창.
/// 데이터 변경(추가/수정/삭제)과 선택은 모두 이 창을 거친다. 변경 전 Undo를 기록하고, 변경 후 View를 다시 만든다.
/// 현재는 저장 기능이 없어 메모리상의 TimelineData를 편집한다. (Save/Load는 추후 추가)
/// </summary>
public class TimelineWindow : EditorWindow
{
    private const float MinLaneWidth = 100f;
    private const float SplitterWidth = 5f;
    private const string HeaderWidthPrefsKey = "StateEditor.TimelineWindow.HeaderWidth";

    private const float ZoomStep = 1.1f;
    private const float WheelScrollPixels = 20f;
    private const float DefaultClipDuration = 1f;

    private static List<Type> _clipTypes;

    [SerializeField] private TimelineData _data;
    [SerializeField] private TimelineViewState _state = new TimelineViewState();
    [SerializeField] private string _selectedId;                              // 대표 선택(인스펙터 표시, Shift 범위 선택 기준)
    [SerializeField] private List<string> _selectedIds = new List<string>();  // 전체 선택

    private SerializedObject _serializedData;

    private VisualElement _trackArea;
    private VisualElement _corner;
    private VisualElement _headerSplitter;
    private VisualElement _dropIndicator;
    private TimelineRulerView _ruler;
    private ScrollView _scroll;
    private VisualElement _playhead;
    private Label _timeLabel;
    private TimelineInspectorView _inspector;

    private readonly List<TrackRowView> _rows = new List<TrackRowView>();
    private readonly List<ClipView> _clipViews = new List<ClipView>();
    private readonly List<bool> _treeGuideStack = new List<bool>();

    // 행 드래그 상태
    private readonly List<TimelineItem> _dragItems = new List<TimelineItem>();
    private TrackGroup _dropParent;
    private int _dropIndex;
    private bool _dropValid;
    private Vector2 _rowDragLastPointer;                    // 마지막 포인터 위치 (패널 좌표, 자동 스크롤용)
    private IVisualElementScheduledItem _rowDragAutoScroll;

    private bool _isPanning;

    // 영역(마키) 선택 상태
    private const float MarqueeThreshold = 4f;
    private VisualElement _marquee;
    private bool _marqueePressed;
    private bool _marqueeActive;
    private Vector2 _marqueePressLocal;                             // 누른 위치 (_trackArea 로컬, 시작 거리 판정용)
    private float _marqueeStartTime;                                // 시작점 시간(초) - 가로 스크롤해도 유지
    private float _marqueeStartContentY;                            // 시작점 y (스크롤 내용 좌표) - 세로 스크롤해도 유지
    private Vector2 _marqueeLastPointer;                            // 마지막 포인터 위치 (패널 좌표, 자동 스크롤용)
    private IVisualElementScheduledItem _marqueeAutoScroll;
    private readonly List<string> _marqueeBaseIds = new List<string>(); // Ctrl/Shift로 시작했을 때 유지할 기존 Clip 선택
    private float _panStartX;
    private float _panStartScrollTime;

    [MenuItem("Tools/State Editor/Timeline")]
    public static void Open()
    {
        var window = GetWindow<TimelineWindow>();
        window.titleContent = new GUIContent("State Timeline");
        window.minSize = new Vector2(600f, 300f);
    }

    /// <summary>
    /// ClipData와 상속 클래스 중 생성 가능한 타입 목록. (Add Clip 메뉴용)
    /// </summary>
    public static IReadOnlyList<Type> ClipTypes
    {
        get
        {
            if (_clipTypes == null)
            {
                _clipTypes = new List<Type> { typeof(ClipData) };
                foreach (Type type in TypeCache.GetTypesDerivedFrom<ClipData>())
                {
                    if (!type.IsAbstract && !type.IsGenericTypeDefinition)
                        _clipTypes.Add(type);
                }
                _clipTypes.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            }
            return _clipTypes;
        }
    }

    public TimelineData Data => _data;
    public TimelineViewState State => _state;
    public string SelectedId => _selectedId;

    /// <summary>
    /// Clip 드래그 중이면 true. 드래그 중에는 View 재생성을 막는다.
    /// </summary>
    public bool IsClipDragging { get; set; }

    public SerializedObject SerializedData
    {
        get
        {
            if (_serializedData == null || _serializedData.targetObject != _data)
                _serializedData = new SerializedObject(_data);
            return _serializedData;
        }
    }

    #region Unity

    private void OnEnable()
    {
        EnsureData();
        _state.headerWidth = Mathf.Max(TimelineViewState.MinHeaderWidth,
            EditorPrefs.GetFloat(HeaderWidthPrefsKey, TimelineViewState.DefaultHeaderWidth));
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndoRedo;
    }

    private void OnDestroy()
    {
        // 저장 기능이 생기기 전까지는 창을 닫으면 메모리 데이터를 정리한다.
        if (_data != null && !EditorUtility.IsPersistent(_data))
            DestroyImmediate(_data);
    }

    private void CreateGUI()
    {
        EnsureData();

        VisualElement root = rootVisualElement;
        StyleSheet styleSheet = LoadStyleSheet();
        if (styleSheet != null)
            root.styleSheets.Add(styleSheet);
        root.AddToClassList("timeline-window");

        root.Add(BuildToolbar());

        var split = new TwoPaneSplitView(1, 300f, TwoPaneSplitViewOrientation.Horizontal);
        split.style.flexGrow = 1f;
        split.Add(BuildTrackArea());
        _inspector = new TimelineInspectorView(this);
        split.Add(_inspector);
        root.Add(split);

        // 인스펙터 등에서 SerializedObject로 값이 바뀌면 화면을 갱신한다.
        root.TrackSerializedObjectValue(SerializedData, OnSerializedDataChanged);

        RebuildTracks();
        RefreshInspector();
    }

    #endregion

    #region Build UI

    private VisualElement BuildToolbar()
    {
        var toolbar = new Toolbar();
        toolbar.Add(new ToolbarButton(() => AddGroup(GetSelectedGroup())) { text = "+ Group", tooltip = "선택한 Group 안(없으면 루트)에 Group 추가" });
        toolbar.Add(new ToolbarButton(() => AddTrack(GetSelectedGroup())) { text = "+ Track", tooltip = "선택한 Group 안(없으면 루트)에 Track 추가" });
        toolbar.Add(new ToolbarSpacer { flex = true });

        _timeLabel = new Label();
        _timeLabel.AddToClassList("timeline-time-label");
        toolbar.Add(_timeLabel);

        var displayModeField = new EnumField(_state.displayMode);
        displayModeField.AddToClassList("timeline-display-mode");
        displayModeField.RegisterValueChangedCallback(evt =>
        {
            _state.displayMode = (TimeDisplayMode)evt.newValue;
            RefreshLayout();
            _inspector?.RefreshInfo();
        });
        toolbar.Add(displayModeField);

        var snapToggle = new ToolbarToggle { text = "Snap", value = _state.snap };
        snapToggle.RegisterValueChangedCallback(evt => _state.snap = evt.newValue);
        toolbar.Add(snapToggle);

        return toolbar;
    }

    private VisualElement BuildTrackArea()
    {
        _trackArea = new VisualElement { focusable = true };
        _trackArea.AddToClassList("timeline-track-area");

        var rulerRow = new VisualElement();
        rulerRow.AddToClassList("timeline-ruler-row");
        _corner = new VisualElement();
        _corner.AddToClassList("timeline-corner");
        _corner.style.width = _state.headerWidth;
        rulerRow.Add(_corner);
        _ruler = new TimelineRulerView(this);
        _ruler.RegisterCallback<GeometryChangedEvent>(_ => RefreshLayout());
        rulerRow.Add(_ruler);
        _trackArea.Add(rulerRow);

        _scroll = new ScrollView(ScrollViewMode.Vertical);
        _scroll.AddToClassList("timeline-scroll");
        _scroll.RegisterCallback<PointerDownEvent>(OnScrollPointerDown);
        _scroll.AddManipulator(new ContextualMenuManipulator(evt =>
        {
            evt.menu.AppendAction("Add Group", _ => AddGroup(null));
            evt.menu.AppendAction("Add Track", _ => AddTrack(null));
        }));
        _trackArea.Add(_scroll);

        _playhead = new VisualElement { pickingMode = PickingMode.Ignore };
        _playhead.AddToClassList("timeline-playhead");
        _trackArea.Add(_playhead);

        // 행 드래그 시 놓을 위치 표시
        _dropIndicator = new VisualElement { pickingMode = PickingMode.Ignore };
        _dropIndicator.AddToClassList("timeline-drop-indicator");
        _dropIndicator.style.display = DisplayStyle.None;
        _trackArea.Add(_dropIndicator);

        // 드래그 영역 선택 표시
        _marquee = new VisualElement { pickingMode = PickingMode.Ignore };
        _marquee.AddToClassList("timeline-marquee");
        _marquee.style.display = DisplayStyle.None;
        _trackArea.Add(_marquee);

        // 헤더 영역과 Clip 영역 사이의 폭 조절 분할선 (가장 위에 놓이도록 마지막에 추가)
        _headerSplitter = new VisualElement();
        _headerSplitter.AddToClassList("timeline-header-splitter");
        _headerSplitter.style.width = SplitterWidth;
        _headerSplitter.style.left = _state.headerWidth - SplitterWidth * 0.5f;
        _headerSplitter.RegisterCallback<PointerDownEvent>(OnSplitterPointerDown);
        _headerSplitter.RegisterCallback<PointerMoveEvent>(OnSplitterPointerMove);
        _headerSplitter.RegisterCallback<PointerUpEvent>(OnSplitterPointerUp);
        _trackArea.Add(_headerSplitter);

        _trackArea.RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
        _trackArea.RegisterCallback<PointerDownEvent>(OnTrackAreaPointerDown, TrickleDown.TrickleDown);
        _trackArea.RegisterCallback<PointerDownEvent>(OnMarqueePointerDown);
        _trackArea.RegisterCallback<PointerCaptureOutEvent>(_ => EndMarquee());
        _trackArea.RegisterCallback<PointerMoveEvent>(OnTrackAreaPointerMove);
        _trackArea.RegisterCallback<PointerUpEvent>(OnTrackAreaPointerUp);
        _trackArea.RegisterCallback<KeyDownEvent>(OnKeyDown);

        return _trackArea;
    }

    private StyleSheet LoadStyleSheet()
    {
        // 스크립트와 같은 폴더의 TimelineWindow.uss를 찾는다. (폴더를 옮겨도 동작하도록)
        string scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        if (scriptPath.IsNullOrEmpty())
            return null;

        string ussPath = Path.Combine(Path.GetDirectoryName(scriptPath) ?? string.Empty, "TimelineWindow.uss").Replace('\\', '/');
        return AssetDatabase.LoadAssetAtPath<StyleSheet>(ussPath);
    }

    #endregion

    #region View Refresh

    /// <summary>
    /// 데이터 구조가 바뀌었을 때 Group/Track/Clip View를 모두 다시 만든다.
    /// </summary>
    public void RebuildTracks()
    {
        if (_scroll == null)
            return;

        _scroll.Clear();
        _rows.Clear();
        _clipViews.Clear();
        _treeGuideStack.Clear();

        BuildRows(_data.Items, null, 0);

        RefreshLayout();
        ApplySelection();
    }

    public void RegisterClipView(ClipView clipView)
    {
        _clipViews.Add(clipView);
    }

    /// <summary>
    /// 줌/스크롤/시간 값이 바뀌었을 때 위치만 갱신한다. (View 재생성 없음)
    /// </summary>
    public void RefreshLayout()
    {
        if (_ruler == null)
            return;

        foreach (ClipView clipView in _clipViews)
            clipView.UpdateLayout();

        foreach (TrackRowView row in _rows)
            row.SortClipViews();

        _ruler.Refresh();
        UpdatePlayhead();
    }

    /// <summary>
    /// 행을 재귀로 만든다.
    /// _treeGuideStack[k]는 경로상 깊이 k+1 항목 아래에 형제가 더 있는지(세로선을 이어 그릴지) 여부다.
    /// </summary>
    private void BuildRows(List<TimelineItem> items, TrackGroup parent, int depth)
    {
        int lastIndex = items.FindLastIndex(item => item != null);
        for (int i = 0; i <= lastIndex; i++)
        {
            TimelineItem item = items[i];
            if (item == null)
                continue;

            // 루트(depth 0) 항목은 계층선을 그리지 않는다.
            bool pushGuide = depth > 0;
            if (pushGuide)
                _treeGuideStack.Add(i < lastIndex);

            var row = new TrackRowView(this, item, parent, depth, _treeGuideStack.ToArray());
            _rows.Add(row);
            _scroll.Add(row);

            if (item is TrackGroup group && group.Expanded)
                BuildRows(group.Children, group, depth + 1);

            if (pushGuide)
                _treeGuideStack.RemoveAt(_treeGuideStack.Count - 1);
        }
    }

    private void UpdatePlayhead()
    {
        float x = _state.TimeToPixel(_state.playheadTime);
        float laneWidth = _ruler.contentRect.width;
        bool visible = !float.IsNaN(laneWidth) && x >= 0f && x <= laneWidth;

        _playhead.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        _playhead.style.left = _state.headerWidth + x;

        string text = _state.FormatTimeWithUnit(_state.playheadTime);
        if (_state.IsFrameMode)
            text += $"  ({_state.playheadTime:0.00}s)";
        _timeLabel.text = text;
    }

    private void RefreshInspector()
    {
        _inspector?.SetTarget(_data.FindElement(_selectedId));
    }

    private void OnSerializedDataChanged(SerializedObject serializedObject)
    {
        if (IsClipDragging)
            return;

        RebuildTracks();
        _inspector?.RefreshInfo();
    }

    private void OnUndoRedo()
    {
        if (_data == null)
            return;

        _serializedData?.Update();
        RebuildTracks();
        RefreshInspector();
    }

    #endregion

    #region Selection

    public bool IsSelected(string id)
    {
        return id != null && _selectedIds.Contains(id);
    }

    /// <summary>
    /// id 하나만 선택한다. null이면 선택 해제.
    /// </summary>
    public void Select(string id)
    {
        if (_selectedId == id && _selectedIds.Count == (id == null ? 0 : 1))
            return;

        SetSelection(id);
        ApplySelection();
        RefreshInspector();
    }

    /// <summary>
    /// Ctrl(Cmd)+클릭: 선택에 추가하거나 빼낸다.
    /// Group/Track과 Clip은 함께 선택하지 않는다. (다른 종류를 추가하면 기존 선택에서 그 종류를 뺀다)
    /// </summary>
    public void ToggleSelect(string id)
    {
        if (_selectedIds.Remove(id))
        {
            if (_selectedId == id)
                _selectedId = _selectedIds.Count > 0 ? _selectedIds[_selectedIds.Count - 1] : null;

            ApplySelection();
            RefreshInspector();
            return;
        }

        AddToSelection(id);
    }

    /// <summary>
    /// 선택에 추가한다. (이미 선택되어 있으면 대표 선택만 바꾼다)
    /// Group/Track과 Clip은 함께 선택하지 않는다.
    /// </summary>
    public void AddToSelection(string id)
    {
        bool isClip = _data.FindElement(id) is ClipData;
        _selectedIds.RemoveAll(selectedId => (_data.FindElement(selectedId) is ClipData) != isClip);

        if (!_selectedIds.Contains(id))
            _selectedIds.Add(id);
        _selectedId = id;

        ApplySelection();
        RefreshInspector();
    }

    /// <summary>
    /// Shift+클릭: 대표 선택 행부터 id 행까지 화면 순서대로 선택한다. Group/Track 행 전용.
    /// </summary>
    public void SelectRange(string id)
    {
        int anchorIndex = _rows.FindIndex(row => row.Item.Id == _selectedId);
        int targetIndex = _rows.FindIndex(row => row.Item.Id == id);
        if (anchorIndex < 0 || targetIndex < 0)
        {
            Select(id);
            return;
        }

        _selectedIds.Clear();
        int from = Mathf.Min(anchorIndex, targetIndex);
        int to = Mathf.Max(anchorIndex, targetIndex);
        for (int i = from; i <= to; i++)
            _selectedIds.Add(_rows[i].Item.Id);

        // 대표 선택(기준점)은 유지한다.
        ApplySelection();
        RefreshInspector();
    }

    /// <summary>
    /// 화면에 보이는 선택된 Group/Track을 화면 순서대로 반환한다.
    /// </summary>
    public List<TimelineItem> GetSelectedItems()
    {
        var items = new List<TimelineItem>();
        foreach (TrackRowView row in _rows)
        {
            if (IsSelected(row.Item.Id))
                items.Add(row.Item);
        }
        return items;
    }

    private void SetSelection(string id)
    {
        _selectedIds.Clear();
        if (id != null)
            _selectedIds.Add(id);
        _selectedId = id;
    }

    /// <summary>
    /// 선택된 Clip들의 View를 반환한다.
    /// </summary>
    public List<ClipView> GetSelectedClipViews()
    {
        return _clipViews.FindAll(view => IsSelected(view.Clip.Id));
    }

    private void ApplySelection()
    {
        foreach (TrackRowView row in _rows)
            row.SetSelected(IsSelected(row.Item.Id));

        foreach (ClipView clipView in _clipViews)
            clipView.SetSelected(IsSelected(clipView.Clip.Id));

        // 선택된 Clip이 위에 그려지도록 다시 정렬한다.
        foreach (TrackRowView row in _rows)
            row.SortClipViews();
    }

    private TrackGroup GetSelectedGroup()
    {
        return _data.FindElement(_selectedId) as TrackGroup;
    }

    #endregion

    #region Lock / Mute / Solo

    /// <summary>
    /// lock(자신 또는 상위)이 아니면 편집 가능.
    /// </summary>
    public bool CanEdit(TimelineElement element)
    {
        return element != null && !_data.IsLocked(element);
    }

    /// <summary>
    /// 편집 가능하고, Group이면 하위에 lock된 항목도 없어야 삭제 가능.
    /// </summary>
    public bool CanDelete(TimelineElement element)
    {
        if (!CanEdit(element))
            return false;

        return !(element is TimelineItem item) || !_data.HasLockedDescendant(item);
    }

    public DropdownMenuAction.Status GetEditStatus(TimelineElement element)
    {
        return CanEdit(element) ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled;
    }

    public DropdownMenuAction.Status GetDeleteStatus(TimelineElement element)
    {
        return CanDelete(element) ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled;
    }

    public void ToggleLock(TimelineItem item)
    {
        ToggleFlag(item, "Lock", target => target.Locked, (target, value) => target.Locked = value);
    }

    public void ToggleMute(TimelineItem item)
    {
        ToggleFlag(item, "Mute", target => target.Muted, (target, value) => target.Muted = value);
    }

    public void ToggleSolo(TimelineItem item)
    {
        ToggleFlag(item, "Solo", target => target.Solo, (target, value) => target.Solo = value);
    }

    /// <summary>
    /// 클릭한 항목의 값을 뒤집고, 그 항목이 여러 개 선택에 포함되어 있으면 선택된 Group/Track 모두에 같은 값을 적용한다.
    /// (각자 뒤집지 않고 클릭한 항목 기준으로 통일한다)
    /// </summary>
    private void ToggleFlag(TimelineItem item, string flagName, Func<TimelineItem, bool> getter, Action<TimelineItem, bool> setter)
    {
        bool value = !getter(item);

        List<TimelineItem> targets = IsSelected(item.Id) && _selectedIds.Count > 1
            ? GetSelectedItems()
            : new List<TimelineItem>();
        if (!targets.Contains(item))
            targets.Add(item);

        RecordUndo(targets.Count == 1 ? $"Toggle {flagName}" : $"Toggle {flagName} ({targets.Count} Items)");
        foreach (TimelineItem target in targets)
            setter(target, value);

        CommitChangeKeepSelection();
    }

    #endregion

    #region Row Drag

    /// <summary>
    /// 행을 드래그로 옮길 수 있는지 여부.
    /// 자신/상위가 lock이거나 하위에 lock 항목이 있으면 옮길 수 없다.
    /// </summary>
    public bool CanMoveItem(TimelineItem item)
    {
        return CanDelete(item);
    }

    /// <summary>
    /// row를 드래그할 때 함께 옮길 항목들.
    /// row가 선택에 포함되어 있으면 선택된 항목 전체, 아니면 row 하나.
    /// 상위 Group이 함께 선택된 항목은 Group과 같이 움직이므로 뺀다.
    /// </summary>
    public List<TimelineItem> GetDragItems(TrackRowView row)
    {
        List<TimelineItem> items = IsSelected(row.Item.Id) ? GetSelectedItems() : new List<TimelineItem> { row.Item };
        items.RemoveAll(item => items.Exists(other => other is TrackGroup group && _data.IsDescendantOf(item, group)));
        return items;
    }

    /// <summary>
    /// 함께 옮길 항목이 모두 이동 가능할 때만 드래그를 시작할 수 있다.
    /// </summary>
    public bool CanStartRowDrag(TrackRowView row)
    {
        List<TimelineItem> items = GetDragItems(row);
        return items.Count > 0 && items.TrueForAll(CanMoveItem);
    }

    public void BeginRowDrag(TrackRowView row)
    {
        _dragItems.Clear();
        _dragItems.AddRange(GetDragItems(row));
        foreach (TrackRowView dragRow in _rows)
            dragRow.EnableInClassList("dragging", _dragItems.Contains(dragRow.Item));
        _dropValid = false;
    }

    /// <summary>
    /// 포인터 위치(패널 좌표)로 놓을 위치를 계산하고 표시를 갱신한다.
    /// </summary>
    public void UpdateRowDrag(Vector2 panelPosition)
    {
        if (_dragItems.Count == 0)
            return;

        _rowDragLastPointer = panelPosition;
        if (_rowDragAutoScroll == null)
            _rowDragAutoScroll = _trackArea.schedule.Execute(RowDragAutoScrollTick).Every(16);
        else
            _rowDragAutoScroll.Resume();

        RefreshRowDrop(panelPosition);
    }

    /// <summary>
    /// 포인터 위치로 놓을 위치를 다시 계산하고 표시를 갱신한다.
    /// </summary>
    private void RefreshRowDrop(Vector2 panelPosition)
    {
        _dropValid = TryGetDropTarget(panelPosition, out _dropParent, out _dropIndex, out Rect indicatorRect, out bool isInto)
                     && IsValidMoveTarget(_dragItems, _dropParent);

        if (!_dropValid)
        {
            _dropIndicator.style.display = DisplayStyle.None;
            return;
        }

        Vector2 topLeft = _trackArea.WorldToLocal(indicatorRect.position);
        _dropIndicator.style.display = DisplayStyle.Flex;
        _dropIndicator.style.left = topLeft.x;
        _dropIndicator.style.top = topLeft.y;
        _dropIndicator.style.width = indicatorRect.width;
        _dropIndicator.style.height = indicatorRect.height;
        _dropIndicator.EnableInClassList("into", isInto);
    }

    /// <summary>
    /// 드래그를 끝낸다. commit이면 계산된 위치로 옮긴다.
    /// </summary>
    public void EndRowDrag(bool commit)
    {
        _dropIndicator.style.display = DisplayStyle.None;
        _rowDragAutoScroll?.Pause();
        SetVerticalScroll(_scroll.scrollOffset.y);
        if (_dragItems.Count == 0)
            return;

        foreach (TrackRowView row in _rows)
            row.RemoveFromClassList("dragging");

        var items = new List<TimelineItem>(_dragItems);
        _dragItems.Clear();

        if (commit && _dropValid)
            MoveItems(items, _dropParent, _dropIndex);

        _dropValid = false;
    }

    /// <summary>
    /// items를 순서를 유지한 채 parent(null이면 루트)의 index 위치에 연속으로 옮긴다.
    /// </summary>
    public void MoveItems(List<TimelineItem> items, TrackGroup parent, int index)
    {
        if (items.Count == 0 || !items.TrueForAll(CanMoveItem) || !IsValidMoveTarget(items, parent))
            return;

        List<TimelineItem> newList = parent != null ? parent.Children : _data.Items;

        // 같은 리스트에서 index 앞에 있던 항목이 빠지는 만큼 인덱스가 당겨진다.
        int removedBefore = 0;
        foreach (TimelineItem item in items)
        {
            int oldIndex = newList.IndexOf(item);
            if (oldIndex >= 0 && oldIndex < index)
                removedBefore++;
        }

        RecordUndo(items.Count == 1 ? $"Move {items[0].Name}" : $"Move {items.Count} Items");
        foreach (TimelineItem item in items)
            _data.FindContainingList(item)?.Remove(item);

        newList.InsertRange(Mathf.Clamp(index - removedBefore, 0, newList.Count), items);
        if (parent != null)
            parent.Expanded = true;

        CommitChangeKeepSelection();
    }

    /// <summary>
    /// 옮기는 항목 자신이나 그 하위 Group 안으로는 옮길 수 없고, lock된 Group 안으로도 옮길 수 없다.
    /// </summary>
    private bool IsValidMoveTarget(List<TimelineItem> items, TrackGroup parent)
    {
        if (parent == null)
            return true;

        foreach (TimelineItem item in items)
        {
            if (parent == item || (item is TrackGroup group && _data.IsDescendantOf(parent, group)))
                return false;
        }

        return CanEdit(parent);
    }

    /// <summary>
    /// 포인터가 놓인 행과 위치로 놓을 곳(부모, 인덱스)과 표시 영역을 구한다.
    /// Track 행: 위쪽 절반 = 앞, 아래쪽 절반 = 뒤.
    /// Group 행: 위 25% = 앞, 가운데 = Group 안 마지막, 아래 25% = 뒤 (펼쳐진 Group에 자식이 있으면 Group 안 처음).
    /// 마지막 행보다 아래 = 루트 맨 뒤.
    /// </summary>
    private bool TryGetDropTarget(Vector2 panelPosition, out TrackGroup parent, out int index, out Rect indicatorRect, out bool isInto)
    {
        parent = null;
        index = _data.Items.Count;
        indicatorRect = default;
        isInto = false;

        const float LineThickness = 2f;
        Rect area = _trackArea.worldBound;

        foreach (TrackRowView row in _rows)
        {
            Rect bound = row.worldBound;
            if (panelPosition.y < bound.yMin || panelPosition.y >= bound.yMax)
                continue;

            float ratio = (panelPosition.y - bound.yMin) / bound.height;
            List<TimelineItem> siblings = row.ParentGroup != null ? row.ParentGroup.Children : _data.Items;
            int rowIndex = siblings.IndexOf(row.Item);
            int lineDepth = row.Depth;
            bool lineBelow;

            if (row.Item is TrackGroup group && ratio >= 0.25f)
            {
                bool hasVisibleChildren = group.Expanded && group.Children.Count > 0;
                if (ratio <= 0.75f)
                {
                    parent = group;
                    index = group.Children.Count;
                    isInto = true;
                    indicatorRect = bound;
                    return true;
                }

                if (hasVisibleChildren)
                {
                    parent = group;
                    index = 0;
                    lineDepth = row.Depth + 1;
                }
                else
                {
                    parent = row.ParentGroup;
                    index = rowIndex + 1;
                }
                lineBelow = true;
            }
            else if (row.Item is TrackGroup || ratio < 0.5f)
            {
                parent = row.ParentGroup;
                index = rowIndex;
                lineBelow = false;
            }
            else
            {
                parent = row.ParentGroup;
                index = rowIndex + 1;
                lineBelow = true;
            }

            float lineX = bound.xMin + TrackRowView.GetIndentX(lineDepth);
            float lineY = (lineBelow ? bound.yMax : bound.yMin) - LineThickness * 0.5f;
            indicatorRect = new Rect(lineX, lineY, area.xMax - lineX, LineThickness);
            return true;
        }

        // 마지막 행 아래 빈 영역 → 루트 맨 뒤
        if (_rows.Count == 0)
        {
            index = 0;
            return false;
        }

        Rect lastBound = _rows[_rows.Count - 1].worldBound;
        if (panelPosition.y < lastBound.yMax)
            return false;

        float x = lastBound.xMin + TrackRowView.GetIndentX(0);
        indicatorRect = new Rect(x, lastBound.yMax - LineThickness * 0.5f, area.xMax - x, LineThickness);
        return true;
    }

    /// <summary>
    /// 행 드래그 중 포인터가 목록 위/아래 끝 근처(또는 밖)에 있으면 그 방향으로 스크롤한다.
    /// 포인터를 움직이지 않아도 계속 스크롤되도록 타이머로 호출된다. (영역 선택과 같은 방식)
    /// </summary>
    private void RowDragAutoScrollTick()
    {
        if (_dragItems.Count == 0)
            return;

        const float EdgeSize = 20f;
        Rect viewport = _scroll.contentViewport.worldBound;
        Vector2 pointer = _rowDragLastPointer;

        float oldOffsetY = _scroll.scrollOffset.y;
        if (pointer.y < viewport.yMin + EdgeSize)
            SetVerticalScroll(oldOffsetY - GetAutoScrollStep(viewport.yMin + EdgeSize - pointer.y));
        else if (pointer.y > viewport.yMax - EdgeSize)
            SetVerticalScroll(oldOffsetY + GetAutoScrollStep(pointer.y - (viewport.yMax - EdgeSize)));

        // 스크롤되면 포인터 아래 행이 바뀌므로 놓을 위치를 다시 계산한다.
        if (!Mathf.Approximately(oldOffsetY, _scroll.scrollOffset.y))
            RefreshRowDrop(pointer);
    }

    /// <summary>
    /// 세로 스크롤 값을 0 ~ (내용 높이 - 화면 높이) 범위로 제한해서 설정한다.
    /// 내용이 화면보다 작을 때 ScrollView가 음수 값을 막지 않아 행이 밀려 그려지는 문제를 막는다.
    /// </summary>
    private void SetVerticalScroll(float y)
    {
        float maxOffset = Mathf.Max(0f, _scroll.contentContainer.layout.height - _scroll.contentViewport.layout.height);
        if (float.IsNaN(maxOffset))
            maxOffset = 0f;

        y = Mathf.Clamp(y, 0f, maxOffset);
        if (!Mathf.Approximately(y, _scroll.scrollOffset.y))
            _scroll.scrollOffset = new Vector2(_scroll.scrollOffset.x, y);
    }

    #endregion

    #region Edit Commands

    public void AddGroup(TrackGroup parent)
    {
        if (parent != null && !CanEdit(parent))
            return;

        RecordUndo("Add Group");
        var group = new TrackGroup { Name = $"Group {_data.CountItems<TrackGroup>() + 1}" };
        AddItem(parent, group);
        CommitChange(group.Id);
    }

    public void AddTrack(TrackGroup parent)
    {
        if (parent != null && !CanEdit(parent))
            return;

        RecordUndo("Add Track");
        var track = new TrackData { Name = $"Track {_data.CountItems<TrackData>() + 1}" };
        AddItem(parent, track);
        CommitChange(track.Id);
    }

    /// <summary>
    /// time 위치에 Clip을 추가한다. 그 자리에 둘 수 없으면 Track의 마지막 Clip 뒤에 붙인다.
    /// </summary>
    public void AddClip(TrackData track, Type clipType, float time)
    {
        if (track == null || clipType == null || !CanEdit(track))
            return;

        var clip = (ClipData)Activator.CreateInstance(clipType);
        clip.Name = ObjectNames.NicifyVariableName(clipType.Name);
        clip.Duration = DefaultClipDuration;

        RecordUndo("Add Clip");
        float endTime = track.GetEndTime();
        clip.Start = _state.SnapTime(Mathf.Max(0f, time));
        track.AddClip(clip);
        if (!track.IsValidLayout())
        {
            clip.Start = endTime;
            track.RefreshBlends();
        }

        CommitChange(clip.Id);
    }

    public void AppendAddClipMenu(DropdownMenu menu, TrackData track, float time)
    {
        foreach (Type type in ClipTypes)
        {
            Type clipType = type;
            menu.AppendAction($"Add Clip/{ObjectNames.NicifyVariableName(clipType.Name)}", _ => AddClip(track, clipType, time), _ => GetEditStatus(track));
        }
    }

    public void Rename(TimelineElement element, string newName)
    {
        if (element == null || element.Name == newName || !CanEdit(element))
            return;

        RecordUndo("Rename");
        element.Name = newName;
        CommitChange(element.Id);
    }

    public void DeleteElement(TimelineElement element)
    {
        if (!CanDelete(element))
            return;

        RecordUndo($"Delete {element.Name}");
        if (!_data.Remove(element))
            return;

        if (IsSelected(element.Id))
            CommitChange(null);
        else
            CommitChangeKeepSelection();
    }

    /// <summary>
    /// 선택된 항목(화면에 보이는 Group/Track과 선택된 Clip)을 모두 삭제한다. 삭제할 수 없는 항목은 건너뛴다.
    /// </summary>
    public void DeleteSelection()
    {
        List<TimelineElement> targets = GetDeleteTargets();
        if (targets.Count == 0)
            return;

        RecordUndo(targets.Count == 1 ? $"Delete {targets[0].Name}" : $"Delete {targets.Count} Items");
        foreach (TimelineElement element in targets)
            _data.Remove(element);

        CommitChange(null);
    }

    /// <summary>
    /// 우클릭한 행/Clip이 여러 개 선택에 포함되어 있으면 선택 전체를, 아니면 그 항목만 삭제한다.
    /// </summary>
    public void DeleteFromContextMenu(TimelineElement element)
    {
        if (IsSelected(element.Id) && _selectedIds.Count > 1)
            DeleteSelection();
        else
            DeleteElement(element);
    }

    public DropdownMenuAction.Status GetContextDeleteStatus(TimelineElement element)
    {
        if (IsSelected(element.Id) && _selectedIds.Count > 1)
            return GetDeleteTargets().Count > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled;

        return GetDeleteStatus(element);
    }

    /// <summary>
    /// 선택 중 삭제 가능한 항목. (화면에 보이는 Group/Track + 선택된 Clip)
    /// </summary>
    private List<TimelineElement> GetDeleteTargets()
    {
        var targets = new List<TimelineElement>(GetSelectedItems());
        foreach (ClipView view in GetSelectedClipViews())
            targets.Add(view.Clip);

        targets.RemoveAll(element => !CanDelete(element));
        return targets;
    }

    public void ToggleExpanded(TrackGroup group)
    {
        group.Expanded = !group.Expanded;
        EditorUtility.SetDirty(_data);
        RebuildTracks();
    }

    /// <summary>
    /// Clip의 시작/길이를 바꾼다. 블렌드 규칙에 어긋나는 배치면 적용하지 않는다.
    /// </summary>
    public void ApplyClipTiming(TrackData track, ClipData clip, float start, float duration)
    {
        if (!CanEdit(clip))
            return;

        if (Mathf.Approximately(clip.Start, start) && Mathf.Approximately(clip.Duration, duration))
            return;

        float oldStart = clip.Start;
        float oldDuration = clip.Duration;

        RecordUndo("Edit Clip");
        clip.Start = start;
        clip.Duration = duration;

        if (!track.IsValidLayout())
        {
            clip.Start = oldStart;
            clip.Duration = oldDuration;
            return;
        }

        track.RefreshBlends();
        EditorUtility.SetDirty(_data);
        RefreshLayout();
    }

    /// <summary>
    /// 여러 Clip을 원래 시작 시간 + delta로 옮긴다. (각자 자기 Track 안에서)
    /// 하나라도 블렌드 규칙에 어긋나면 모두 적용하지 않는다.
    /// </summary>
    public void ApplyClipsMove(IReadOnlyList<ClipView> views, IReadOnlyList<float> originStarts, float delta)
    {
        bool changed = false;
        for (int i = 0; i < views.Count; i++)
        {
            if (!CanEdit(views[i].Clip))
                return;

            if (!Mathf.Approximately(views[i].Clip.Start, originStarts[i] + delta))
                changed = true;
        }

        if (!changed)
            return;

        var previousStarts = new float[views.Count];
        RecordUndo("Move Clips");
        for (int i = 0; i < views.Count; i++)
        {
            previousStarts[i] = views[i].Clip.Start;
            views[i].Clip.Start = originStarts[i] + delta;
        }

        bool valid = true;
        foreach (ClipView view in views)
        {
            if (!view.Track.IsValidLayout())
            {
                valid = false;
                break;
            }
        }

        if (!valid)
        {
            for (int i = 0; i < views.Count; i++)
                views[i].Clip.Start = previousStarts[i];
            return;
        }

        foreach (ClipView view in views)
            view.Track.RefreshBlends();

        EditorUtility.SetDirty(_data);
        RefreshLayout();
    }

    public void OnClipDragFinished()
    {
        _serializedData?.Update();
        _inspector?.RefreshInfo();
    }

    /// <summary>
    /// 왼쪽 헤더 영역 폭을 바꾼다. Clip 영역이 MinLaneWidth보다 좁아지지 않게 제한한다.
    /// </summary>
    public void SetHeaderWidth(float width)
    {
        float areaWidth = _trackArea != null ? _trackArea.contentRect.width : float.NaN;
        float maxWidth = float.IsNaN(areaWidth)
            ? Mathf.Max(TimelineViewState.MinHeaderWidth, width)
            : Mathf.Max(TimelineViewState.MinHeaderWidth, areaWidth - MinLaneWidth);

        _state.headerWidth = Mathf.Clamp(width, TimelineViewState.MinHeaderWidth, maxWidth);

        _corner.style.width = _state.headerWidth;
        _headerSplitter.style.left = _state.headerWidth - SplitterWidth * 0.5f;
        foreach (TrackRowView row in _rows)
            row.SetHeaderWidth(_state.headerWidth);

        RefreshLayout();
    }

    public void SetPlayhead(float time)
    {
        _state.playheadTime = Mathf.Max(0f, _state.SnapTime(time));
        UpdatePlayhead();
        _ruler.MarkDirtyRepaint();
    }

    private void AddItem(TrackGroup parent, TimelineItem item)
    {
        if (parent == null)
        {
            _data.Items.Add(item);
            return;
        }

        parent.Children.Add(item);
        parent.Expanded = true;
    }

    private void RecordUndo(string name)
    {
        Undo.RecordObject(_data, name);
    }

    /// <summary>
    /// 변경을 확정하고 selectId 하나만 선택한 상태로 화면을 다시 만든다.
    /// </summary>
    private void CommitChange(string selectId)
    {
        SetSelection(selectId);
        CommitChangeKeepSelection();
    }

    /// <summary>
    /// 변경을 확정하고 현재 선택을 유지한 채 화면을 다시 만든다.
    /// </summary>
    private void CommitChangeKeepSelection()
    {
        EditorUtility.SetDirty(_data);
        _serializedData?.Update();
        RebuildTracks();
        RefreshInspector();
    }

    private void EnsureData()
    {
        if (_data != null)
            return;

        _data = CreateInstance<TimelineData>();
        _data.name = "New Timeline";
        _data.hideFlags = HideFlags.DontSave;
        _serializedData = null;
    }

    #endregion

    #region Input

    private void OnTrackAreaPointerDown(PointerDownEvent evt)
    {
        // 이름 수정 중인 TextField 클릭은 포커스를 뺏지 않는다.
        var targetElement = evt.target as VisualElement;
        if (targetElement is TextField || targetElement?.GetFirstAncestorOfType<TextField>() != null)
            return;

        _trackArea.Focus();

        // 가운데 버튼 드래그로 가로 스크롤
        if (evt.button == 2)
        {
            _isPanning = true;
            _panStartX = evt.position.x;
            _panStartScrollTime = _state.scrollTime;
            _trackArea.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        }
    }

    private void OnTrackAreaPointerMove(PointerMoveEvent evt)
    {
        if (_marqueePressed && _trackArea.HasPointerCapture(evt.pointerId))
        {
            UpdateMarquee(evt.position);
            evt.StopPropagation();
            return;
        }

        if (!_isPanning || !_trackArea.HasPointerCapture(evt.pointerId))
            return;

        _state.scrollTime = Mathf.Max(0f, _panStartScrollTime - (evt.position.x - _panStartX) / _state.pixelsPerSecond);
        RefreshLayout();
    }

    private void OnTrackAreaPointerUp(PointerUpEvent evt)
    {
        if (_marqueePressed && _trackArea.HasPointerCapture(evt.pointerId))
        {
            bool wasActive = _marqueeActive;
            EndMarquee();
            _trackArea.ReleasePointer(evt.pointerId);
            if (wasActive)
                RefreshInspector();
            evt.StopPropagation();
            return;
        }

        if (!_isPanning || !_trackArea.HasPointerCapture(evt.pointerId))
            return;

        _isPanning = false;
        _trackArea.ReleasePointer(evt.pointerId);
    }

    private void OnSplitterPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0)
            return;

        _headerSplitter.CapturePointer(evt.pointerId);
        _headerSplitter.AddToClassList("dragging");
        evt.StopPropagation();
    }

    private void OnSplitterPointerMove(PointerMoveEvent evt)
    {
        if (!_headerSplitter.HasPointerCapture(evt.pointerId))
            return;

        SetHeaderWidth(_trackArea.WorldToLocal(evt.position).x);
        evt.StopPropagation();
    }

    private void OnSplitterPointerUp(PointerUpEvent evt)
    {
        if (!_headerSplitter.HasPointerCapture(evt.pointerId))
            return;

        _headerSplitter.ReleasePointer(evt.pointerId);
        _headerSplitter.RemoveFromClassList("dragging");

        // 드래그가 끝났을 때만 저장한다. (이동 중 매번 쓰지 않도록)
        EditorPrefs.SetFloat(HeaderWidthPrefsKey, _state.headerWidth);
        evt.StopPropagation();
    }

    /// <summary>
    /// Clip 영역의 빈 곳(레인, 빈 행 영역)에서 왼쪽 버튼을 누르면 영역 선택을 준비한다.
    /// 헤더, Clip, 눈금자 위에서는 시작하지 않는다. (Clip/눈금자는 이벤트 전파를 멈추므로 여기까지 오지 않는다)
    /// </summary>
    private void OnMarqueePointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0 || _isPanning)
            return;

        var targetElement = evt.target as VisualElement;
        if (targetElement == null || targetElement is ClipView || targetElement.GetFirstAncestorOfType<ClipView>() != null)
            return;

        Vector2 local = _trackArea.WorldToLocal(evt.position);
        if (local.x < _state.headerWidth)
            return;

        _marqueePressed = true;
        _marqueeActive = false;
        _marqueePressLocal = local;
        _marqueeStartTime = _state.PixelToTime(local.x - _state.headerWidth);
        _marqueeStartContentY = _scroll.contentContainer.WorldToLocal(evt.position).y;
        _marqueeLastPointer = evt.position;

        // Ctrl(Cmd)/Shift로 시작하면 기존 Clip 선택에 더한다.
        _marqueeBaseIds.Clear();
        if (evt.actionKey || evt.shiftKey)
        {
            foreach (ClipView view in GetSelectedClipViews())
                _marqueeBaseIds.Add(view.Clip.Id);
        }

        _trackArea.CapturePointer(evt.pointerId);
    }

    /// <summary>
    /// 영역을 갱신하고 영역에 걸친 Clip을 선택한다.
    /// 시작점은 시간/스크롤 내용 좌표로 저장해 두어 스크롤해도 내용에 붙어 있고,
    /// 현재 포인터는 Clip이 보이는 범위(헤더 오른쪽, 스크롤 화면 안)로 제한한다.
    /// 화면 밖으로 스크롤된 Clip도 영역 안에 있으면 선택된다.
    /// </summary>
    private void UpdateMarquee(Vector2 panelPosition)
    {
        _marqueeLastPointer = panelPosition;

        if (!_marqueeActive)
        {
            if ((_trackArea.WorldToLocal(panelPosition) - _marqueePressLocal).sqrMagnitude < MarqueeThreshold * MarqueeThreshold)
                return;

            _marqueeActive = true;
            if (_marqueeAutoScroll == null)
                _marqueeAutoScroll = _trackArea.schedule.Execute(MarqueeAutoScrollTick).Every(16);
            else
                _marqueeAutoScroll.Resume();
        }

        Rect viewport = _scroll.contentViewport.worldBound;
        float laneLeft = _trackArea.LocalToWorld(new Vector2(_state.headerWidth, 0f)).x;

        // 현재 포인터 (보이는 범위로 제한)
        float currentX = Mathf.Clamp(panelPosition.x, laneLeft, viewport.xMax);
        float currentY = Mathf.Clamp(panelPosition.y, viewport.yMin, viewport.yMax);

        // 시작점 (스크롤된 만큼 반영해 다시 계산)
        float startX = laneLeft + _state.TimeToPixel(_marqueeStartTime);
        float startY = _scroll.contentContainer.LocalToWorld(new Vector2(0f, _marqueeStartContentY)).y;

        // 표시: 보이는 범위로 잘라서 그린다.
        Vector2 drawMin = _trackArea.WorldToLocal(new Vector2(
            Mathf.Clamp(Mathf.Min(startX, currentX), laneLeft, viewport.xMax),
            Mathf.Clamp(Mathf.Min(startY, currentY), viewport.yMin, viewport.yMax)));
        Vector2 drawMax = _trackArea.WorldToLocal(new Vector2(
            Mathf.Clamp(Mathf.Max(startX, currentX), laneLeft, viewport.xMax),
            Mathf.Clamp(Mathf.Max(startY, currentY), viewport.yMin, viewport.yMax)));

        _marquee.style.display = DisplayStyle.Flex;
        _marquee.style.left = drawMin.x;
        _marquee.style.top = drawMin.y;
        _marquee.style.width = drawMax.x - drawMin.x;
        _marquee.style.height = drawMax.y - drawMin.y;

        // 선택: 가로는 시간 범위, 세로는 레인 위치로 판정한다. (화면 밖 Clip 포함)
        float currentTime = _state.PixelToTime(currentX - laneLeft);
        float timeMin = Mathf.Min(_marqueeStartTime, currentTime);
        float timeMax = Mathf.Max(_marqueeStartTime, currentTime);
        float yMin = Mathf.Min(startY, currentY);
        float yMax = Mathf.Max(startY, currentY);

        var ids = new List<string>(_marqueeBaseIds);
        foreach (ClipView view in _clipViews)
        {
            Rect laneBound = view.parent != null ? view.parent.worldBound : view.worldBound;
            bool timeOverlap = view.Clip.Start < timeMax && view.Clip.End > timeMin;
            bool rowOverlap = laneBound.yMin < yMax && laneBound.yMax > yMin;
            if (timeOverlap && rowOverlap && !ids.Contains(view.Clip.Id))
                ids.Add(view.Clip.Id);
        }

        _selectedIds.Clear();
        _selectedIds.AddRange(ids);
        if (!_selectedIds.Contains(_selectedId))
            _selectedId = ids.Count > 0 ? ids[ids.Count - 1] : null;

        ApplySelection();
    }

    /// <summary>
    /// 영역 선택 중 포인터가 Clip 영역 끝 근처(또는 밖)에 있으면 그 방향으로 스크롤한다.
    /// 포인터를 움직이지 않아도 계속 스크롤되도록 타이머로 호출된다.
    /// </summary>
    private void MarqueeAutoScrollTick()
    {
        if (!_marqueeActive)
            return;

        const float EdgeSize = 20f;
        Rect viewport = _scroll.contentViewport.worldBound;
        float laneLeft = _trackArea.LocalToWorld(new Vector2(_state.headerWidth, 0f)).x;
        Vector2 pointer = _marqueeLastPointer;
        bool scrolled = false;

        // 세로
        float oldOffsetY = _scroll.scrollOffset.y;
        if (pointer.y < viewport.yMin + EdgeSize)
            SetVerticalScroll(oldOffsetY - GetAutoScrollStep(viewport.yMin + EdgeSize - pointer.y));
        else if (pointer.y > viewport.yMax - EdgeSize)
            SetVerticalScroll(oldOffsetY + GetAutoScrollStep(pointer.y - (viewport.yMax - EdgeSize)));
        scrolled |= !Mathf.Approximately(oldOffsetY, _scroll.scrollOffset.y);

        // 가로
        float oldScrollTime = _state.scrollTime;
        if (pointer.x < laneLeft + EdgeSize)
            _state.ScrollBy(-GetAutoScrollStep(laneLeft + EdgeSize - pointer.x));
        else if (pointer.x > viewport.xMax - EdgeSize)
            _state.ScrollBy(GetAutoScrollStep(pointer.x - (viewport.xMax - EdgeSize)));
        if (!Mathf.Approximately(oldScrollTime, _state.scrollTime))
        {
            scrolled = true;
            RefreshLayout();
        }

        if (scrolled)
            UpdateMarquee(pointer);
    }

    /// <summary>
    /// 끝에서 많이 벗어날수록 빠르게 스크롤한다. (픽셀/틱)
    /// </summary>
    private static float GetAutoScrollStep(float overshoot)
    {
        return Mathf.Clamp(overshoot * 0.5f, 2f, 30f);
    }

    private void EndMarquee()
    {
        _marqueePressed = false;
        _marqueeActive = false;
        _marqueeBaseIds.Clear();
        _marqueeAutoScroll?.Pause();
        if (_marquee != null)
            _marquee.style.display = DisplayStyle.None;
    }

    private void OnScrollPointerDown(PointerDownEvent evt)
    {
        // Track/Group이 없는 빈 영역 클릭 시 선택 해제
        if (evt.button == 0 && !evt.actionKey && !evt.shiftKey &&
            (evt.target == _scroll || evt.target == _scroll.contentContainer || evt.target == _scroll.contentViewport))
        {
            Select(null);
        }
    }

    /// <summary>
    /// Ctrl(Cmd)+휠: 마우스 위치 기준 줌, Shift+휠 또는 가로 휠: 가로 스크롤, 그 외: 세로 스크롤(ScrollView 기본 동작).
    /// </summary>
    private void OnWheel(WheelEvent evt)
    {
        float laneX = evt.localMousePosition.x - _state.headerWidth;

        if (evt.ctrlKey || evt.commandKey)
        {
            if (laneX < 0f)
                return;

            _state.ZoomAt(laneX, evt.delta.y > 0f ? 1f / ZoomStep : ZoomStep);
            RefreshLayout();
            evt.StopPropagation();
            return;
        }

        bool horizontal = evt.shiftKey || Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y);
        if (horizontal)
        {
            float delta = Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y) ? evt.delta.x : evt.delta.y;
            _state.ScrollBy(delta * WheelScrollPixels);
            RefreshLayout();
            evt.StopPropagation();
        }
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        // 이름 수정 TextField 등 다른 요소의 키 입력은 무시한다.
        if (evt.target != _trackArea)
            return;

        if (evt.keyCode == KeyCode.Delete || evt.keyCode == KeyCode.Backspace)
        {
            DeleteSelection();
            evt.StopPropagation();
        }
    }

    #endregion
}
