using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Clip 드래그 조작. 왼쪽 핸들은 시작 조절, 오른쪽 핸들은 끝 조절, 본체는 이동.
/// 여러 Clip이 선택된 상태에서 선택된 Clip 본체를 끌면 선택된 Clip 전체가 같은 시간만큼 이동한다. (각자 자기 Track 안에서)
/// 길이 조절은 잡은 Clip 하나에만 적용한다.
/// 드래그 한 번이 Undo 한 번이 되도록 Undo 그룹을 묶는다.
/// </summary>
public class ClipDragManipulator : PointerManipulator
{
    private enum Mode
    {
        None,
        Move,
        TrimStart,
        TrimEnd,
    }

    private const float ClickThreshold = 3f;

    private readonly TimelineWindow _window;
    private readonly ClipView _view;

    private Mode _mode = Mode.None;
    private float _pointerStartTime;
    private float _originStart;
    private float _originEnd;
    private int _undoGroup;
    private Vector2 _pressPosition;
    private bool _moved;

    // 함께 이동하는 Clip들과 각자의 원래 시작 시간
    private readonly List<ClipView> _moveViews = new List<ClipView>();
    private readonly List<float> _moveOriginStarts = new List<float>();

    public ClipDragManipulator(TimelineWindow window, ClipView view)
    {
        _window = window;
        _view = view;
        activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
        activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse, modifiers = EventModifiers.Control });
        activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse, modifiers = EventModifiers.Command });
        activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse, modifiers = EventModifiers.Shift });
    }

    protected override void RegisterCallbacksOnTarget()
    {
        target.RegisterCallback<PointerDownEvent>(OnPointerDown);
        target.RegisterCallback<PointerMoveEvent>(OnPointerMove);
        target.RegisterCallback<PointerUpEvent>(OnPointerUp);
        target.RegisterCallback<PointerCaptureOutEvent>(OnPointerCaptureOut);
    }

    protected override void UnregisterCallbacksFromTarget()
    {
        target.UnregisterCallback<PointerDownEvent>(OnPointerDown);
        target.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
        target.UnregisterCallback<PointerUpEvent>(OnPointerUp);
        target.UnregisterCallback<PointerCaptureOutEvent>(OnPointerCaptureOut);
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (!CanStartManipulation(evt))
            return;

        string clipId = _view.Clip.Id;

        // Ctrl(Cmd)+클릭: 선택 추가/해제, Shift+클릭: 선택 추가. 드래그는 하지 않는다.
        if (evt.actionKey)
        {
            _window.ToggleSelect(clipId);
            evt.StopPropagation();
            return;
        }

        if (evt.shiftKey)
        {
            _window.AddToSelection(clipId);
            evt.StopPropagation();
            return;
        }

        // 이미 선택된 Clip이면 여러 개 이동을 위해 선택을 유지한다.
        if (!_window.IsSelected(clipId))
            _window.Select(clipId);

        if (evt.target == _view.LeftHandle)
            _mode = Mode.TrimStart;
        else if (evt.target == _view.RightHandle)
            _mode = Mode.TrimEnd;
        else
            _mode = Mode.Move;

        // 함께 움직일 Clip 수집. 하나라도 lock이면 드래그하지 않는다.
        _moveViews.Clear();
        _moveOriginStarts.Clear();
        if (_mode == Mode.Move)
            _moveViews.AddRange(_window.GetSelectedClipViews());
        if (!_moveViews.Contains(_view))
            _moveViews.Add(_view);

        bool editable = _mode == Mode.Move
            ? _moveViews.TrueForAll(view => _window.CanEdit(view.Clip))
            : _window.CanEdit(_view.Clip);
        if (!editable)
        {
            _mode = Mode.None;
            _moveViews.Clear();
            _window.Select(clipId);
            evt.StopPropagation();
            return;
        }

        foreach (ClipView view in _moveViews)
            _moveOriginStarts.Add(view.Clip.Start);

        _pointerStartTime = GetPointerTime(evt.position);
        _originStart = _view.Clip.Start;
        _originEnd = _view.Clip.End;
        _pressPosition = evt.position;
        _moved = false;

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Edit Clip");
        _undoGroup = Undo.GetCurrentGroup();

        _window.IsClipDragging = true;
        target.CapturePointer(evt.pointerId);
        evt.StopPropagation();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (_mode == Mode.None || !target.HasPointerCapture(evt.pointerId))
            return;

        if (!_moved && ((Vector2)evt.position - _pressPosition).sqrMagnitude >= ClickThreshold * ClickThreshold)
            _moved = true;

        TimelineViewState state = _window.State;
        float delta = GetPointerTime(evt.position) - _pointerStartTime;

        switch (_mode)
        {
            case Mode.TrimStart:
            {
                float start = Mathf.Clamp(state.SnapTime(_originStart + delta), 0f, _originEnd - ClipData.MinDuration);
                _window.ApplyClipTiming(_view.Track, _view.Clip, start, _originEnd - start);
                break;
            }

            case Mode.TrimEnd:
            {
                float duration = Mathf.Max(ClipData.MinDuration, state.SnapTime(_originEnd + delta) - _originStart);
                _window.ApplyClipTiming(_view.Track, _view.Clip, _originStart, duration);
                break;
            }

            default:
            {
                // 잡은 Clip의 시작을 스냅하고, 같은 이동량을 나머지 Clip에 적용한다. (서로 간격 유지)
                float moveDelta = state.SnapTime(_originStart + delta) - _originStart;

                // 가장 앞선 Clip이 0초보다 앞으로 가지 않게 제한한다.
                float minOriginStart = float.MaxValue;
                foreach (float originStart in _moveOriginStarts)
                    minOriginStart = Mathf.Min(minOriginStart, originStart);
                moveDelta = Mathf.Max(moveDelta, -minOriginStart);

                _window.ApplyClipsMove(_moveViews, _moveOriginStarts, moveDelta);
                break;
            }
        }

        evt.StopPropagation();
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        if (_mode == Mode.None || !target.HasPointerCapture(evt.pointerId) || !CanStopManipulation(evt))
            return;

        bool clicked = !_moved;
        target.ReleasePointer(evt.pointerId);
        EndDrag();

        // 여러 개가 선택된 상태에서 움직이지 않고 클릭만 했으면 그 Clip 하나만 선택한다.
        if (clicked)
            _window.Select(_view.Clip.Id);

        evt.StopPropagation();
    }

    private void OnPointerCaptureOut(PointerCaptureOutEvent evt)
    {
        EndDrag();
    }

    private void EndDrag()
    {
        if (_mode == Mode.None)
            return;

        _mode = Mode.None;
        _moveViews.Clear();
        _moveOriginStarts.Clear();
        Undo.CollapseUndoOperations(_undoGroup);
        _window.IsClipDragging = false;
        _window.OnClipDragFinished();
    }

    /// <summary>
    /// 패널 좌표를 레인 기준 시간(초)으로 바꾼다.
    /// </summary>
    private float GetPointerTime(Vector2 panelPosition)
    {
        VisualElement lane = _view.parent;
        float x = lane != null ? lane.WorldToLocal(panelPosition).x : 0f;
        return _window.State.PixelToTime(x);
    }
}
