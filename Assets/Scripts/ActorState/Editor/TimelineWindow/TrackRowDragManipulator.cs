using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 행 헤더를 드래그해 Group/Track의 순서와 소속 Group을 바꾼다.
/// 일정 거리 이상 움직였을 때만 드래그로 판단해, 클릭(선택)과 더블클릭(이름 변경)은 그대로 동작한다.
/// 놓을 위치 계산과 실제 이동은 TimelineWindow가 처리한다.
/// </summary>
public class TrackRowDragManipulator : PointerManipulator
{
    private const float DragThreshold = 5f;

    private readonly TimelineWindow _window;
    private readonly TrackRowView _row;

    private bool _pressed;
    private bool _dragging;
    private Vector2 _pressPosition;

    public TrackRowDragManipulator(TimelineWindow window, TrackRowView row)
    {
        _window = window;
        _row = row;
        activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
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
        // 더블클릭(이름 변경), 이름 입력 중, Ctrl/Shift 선택 클릭에는 드래그하지 않는다.
        if (!CanStartManipulation(evt) || evt.clickCount > 1 || _row.IsRenaming || evt.actionKey || evt.shiftKey)
            return;

        if (!_window.CanStartRowDrag(_row))
            return;

        _pressed = true;
        _dragging = false;
        _pressPosition = evt.position;
        target.CapturePointer(evt.pointerId);
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_pressed || !target.HasPointerCapture(evt.pointerId))
            return;

        if (!_dragging)
        {
            if (((Vector2)evt.position - _pressPosition).sqrMagnitude < DragThreshold * DragThreshold)
                return;

            _dragging = true;
            _window.BeginRowDrag(_row);
        }

        _window.UpdateRowDrag(evt.position);
        evt.StopPropagation();
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        if (!_pressed || !target.HasPointerCapture(evt.pointerId))
            return;

        bool wasDragging = _dragging;

        // ReleasePointer 중 발생하는 PointerCaptureOutEvent에서 취소 처리되지 않도록 상태를 먼저 정리한다.
        _pressed = false;
        _dragging = false;
        target.ReleasePointer(evt.pointerId);

        if (wasDragging)
        {
            _window.EndRowDrag(true);
            evt.StopPropagation();
        }
        else
        {
            // 여러 개가 선택된 상태에서 드래그 없이 클릭만 했으면 그 행 하나만 선택한다.
            _window.Select(_row.Item.Id);
        }
    }

    private void OnPointerCaptureOut(PointerCaptureOutEvent evt)
    {
        if (!_pressed)
            return;

        bool wasDragging = _dragging;
        _pressed = false;
        _dragging = false;

        if (wasDragging)
            _window.EndRowDrag(false);
    }
}
