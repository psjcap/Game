using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 시간 눈금자. 줌 정도에 맞춰 눈금 간격을 고르고, 클릭/드래그로 재생 헤드를 옮긴다.
/// </summary>
public class TimelineRulerView : VisualElement
{
    private static readonly int[] FrameSteps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600, 18000 };
    private static readonly float[] SecondSteps = { 0.01f, 0.02f, 0.05f, 0.1f, 0.2f, 0.5f, 1f, 2f, 5f, 10f, 30f, 60f, 120f, 300f, 600f, 1800f, 3600f };

    private const float MinLabelSpacing = 60f;
    private const float MinTickSpacing = 5f;

    private static readonly Color TickColor = new Color(0.6f, 0.6f, 0.6f, 0.8f);
    private static readonly Color PlayheadColor = new Color(0.9f, 0.25f, 0.25f, 1f);

    private readonly TimelineWindow _window;
    private readonly List<Label> _labels = new List<Label>();

    private float _majorStep = 1f;   // 라벨이 붙는 큰 눈금 간격(초)
    private int _subdivision = 1;    // 큰 눈금 하나를 나누는 작은 눈금 수

    public TimelineRulerView(TimelineWindow window)
    {
        _window = window;
        AddToClassList("timeline-ruler");

        generateVisualContent += OnGenerateVisualContent;
        RegisterCallback<PointerDownEvent>(OnPointerDown);
        RegisterCallback<PointerMoveEvent>(OnPointerMove);
        RegisterCallback<PointerUpEvent>(OnPointerUp);
    }

    /// <summary>
    /// 줌/스크롤/표시 단위가 바뀌었을 때 눈금과 라벨을 갱신한다.
    /// </summary>
    public void Refresh()
    {
        ComputeSteps();
        UpdateLabels();
        MarkDirtyRepaint();
    }

    private void ComputeSteps()
    {
        TimelineViewState state = _window.State;

        if (state.IsFrameMode)
        {
            int fps = state.FrameRate;
            int frames = FrameSteps[FrameSteps.Length - 1];
            foreach (int step in FrameSteps)
            {
                if (step / (float)fps * state.pixelsPerSecond >= MinLabelSpacing)
                {
                    frames = step;
                    break;
                }
            }

            _majorStep = frames / (float)fps;
            _subdivision = frames % 5 == 0 ? 5 : frames % 2 == 0 ? 2 : 1;
        }
        else
        {
            float seconds = SecondSteps[SecondSteps.Length - 1];
            foreach (float step in SecondSteps)
            {
                if (step * state.pixelsPerSecond >= MinLabelSpacing)
                {
                    seconds = step;
                    break;
                }
            }

            _majorStep = seconds;
            // 1, 2, 3, 5 계열 간격을 각각 5, 2, 3, 5칸으로 나눈다.
            int mantissa = Mathf.RoundToInt(seconds / Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(seconds))));
            _subdivision = mantissa == 1 ? 5 : mantissa;
        }

        if (_majorStep / _subdivision * state.pixelsPerSecond < MinTickSpacing)
            _subdivision = 1;
    }

    private void UpdateLabels()
    {
        float width = contentRect.width;
        if (float.IsNaN(width) || width <= 0f)
            return;

        TimelineViewState state = _window.State;
        long first = (long)Mathf.Floor(state.scrollTime / _majorStep);
        int used = 0;

        for (long i = first; ; i++)
        {
            float time = i * _majorStep;
            float x = state.TimeToPixel(time);
            if (x > width)
                break;

            if (x < -MinLabelSpacing)
                continue;

            Label label = GetLabel(used++);
            label.text = state.FormatTime(time);
            label.style.left = x + 3f;
            label.style.display = DisplayStyle.Flex;
        }

        for (int i = used; i < _labels.Count; i++)
            _labels[i].style.display = DisplayStyle.None;
    }

    private Label GetLabel(int index)
    {
        while (_labels.Count <= index)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList("timeline-ruler-label");
            _labels.Add(label);
            Add(label);
        }
        return _labels[index];
    }

    private void OnGenerateVisualContent(MeshGenerationContext context)
    {
        float width = contentRect.width;
        float height = contentRect.height;
        if (width <= 0f || height <= 0f || _majorStep <= 0f)
            return;

        TimelineViewState state = _window.State;
        Painter2D painter = context.painter2D;

        // 눈금
        float minorStep = _majorStep / _subdivision;
        long first = (long)Mathf.Floor(state.scrollTime / minorStep);

        painter.lineWidth = 1f;
        painter.strokeColor = TickColor;
        painter.BeginPath();
        for (long i = first; ; i++)
        {
            float x = state.TimeToPixel(i * minorStep);
            if (x > width)
                break;

            if (x < 0f)
                continue;

            bool isMajor = i % _subdivision == 0;
            float length = isMajor ? height : height * 0.35f;
            x = Mathf.Round(x) + 0.5f;
            painter.MoveTo(new Vector2(x, height));
            painter.LineTo(new Vector2(x, height - length));
        }
        painter.Stroke();

        // 재생 헤드 마커
        float playheadX = state.TimeToPixel(state.playheadTime);
        if (playheadX >= 0f && playheadX <= width)
        {
            painter.fillColor = PlayheadColor;
            painter.BeginPath();
            painter.MoveTo(new Vector2(playheadX - 5f, 0f));
            painter.LineTo(new Vector2(playheadX + 5f, 0f));
            painter.LineTo(new Vector2(playheadX, 8f));
            painter.ClosePath();
            painter.Fill();
        }
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0)
            return;

        this.CapturePointer(evt.pointerId);
        _window.SetPlayhead(_window.State.PixelToTime(evt.localPosition.x));
        evt.StopPropagation();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!this.HasPointerCapture(evt.pointerId))
            return;

        _window.SetPlayhead(_window.State.PixelToTime(evt.localPosition.x));
        evt.StopPropagation();
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        if (!this.HasPointerCapture(evt.pointerId))
            return;

        this.ReleasePointer(evt.pointerId);
        evt.StopPropagation();
    }
}
