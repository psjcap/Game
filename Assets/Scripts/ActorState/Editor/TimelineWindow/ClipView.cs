using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 레인 위의 Clip 하나. 양 끝 핸들로 길이를 조절하고, 본체를 끌어 이동한다.
/// 블렌드 구간은 곡선과 음영으로 그린다.
/// </summary>
public class ClipView : VisualElement
{
    private const int CurveSteps = 16;

    private static readonly Color BlendShadeColor = new Color(0f, 0f, 0f, 0.35f);
    private static readonly Color BlendLineColor = new Color(1f, 1f, 1f, 0.8f);
    private static readonly Color HandleArrowColor = new Color(0.1f, 0.1f, 0.1f, 1f);

    private readonly TimelineWindow _window;
    private readonly Label _label;

    public ClipView(TimelineWindow window, TrackData track, ClipData clip)
    {
        _window = window;
        Track = track;
        Clip = clip;

        AddToClassList("timeline-clip");

        // lock된 Clip은 선택해도 길이 조절 화살표를 표시하지 않는다.
        EnableInClassList("locked", !window.CanEdit(clip));

        // Clip 종류별 색상 (ClipData.ClipColor). USS의 기본 배경색보다 우선한다.
        style.backgroundColor = clip.ClipColor;

        _label = new Label(clip.Name) { pickingMode = PickingMode.Ignore };
        _label.AddToClassList("timeline-clip-label");
        Add(_label);

        // 길이 조절 핸들. 선택된 Clip에만 화살표와 함께 표시된다. (USS: .timeline-clip.selected)
        LeftHandle = new VisualElement { tooltip = "드래그해서 시작 시간 조절" };
        LeftHandle.AddToClassList("timeline-clip-handle");
        LeftHandle.AddToClassList("timeline-clip-handle--left");
        LeftHandle.generateVisualContent += context => DrawHandleArrow(context, LeftHandle.contentRect, true);
        Add(LeftHandle);

        RightHandle = new VisualElement { tooltip = "드래그해서 끝 시간 조절" };
        RightHandle.AddToClassList("timeline-clip-handle");
        RightHandle.AddToClassList("timeline-clip-handle--right");
        RightHandle.generateVisualContent += context => DrawHandleArrow(context, RightHandle.contentRect, false);
        Add(RightHandle);

        generateVisualContent += OnGenerateVisualContent;

        this.AddManipulator(new ClipDragManipulator(window, this));
        this.AddManipulator(new ContextualMenuManipulator(evt =>
        {
            if (!_window.IsSelected(Clip.Id))
                _window.Select(Clip.Id);
            evt.menu.AppendAction("Delete", _ => _window.DeleteFromContextMenu(Clip), _ => _window.GetContextDeleteStatus(Clip));
            evt.StopPropagation();
        }));
    }

    public TrackData Track { get; }
    public ClipData Clip { get; }
    public VisualElement LeftHandle { get; }
    public VisualElement RightHandle { get; }

    /// <summary>
    /// 데이터와 줌/스크롤 상태에 맞춰 위치·크기·표시를 갱신한다.
    /// </summary>
    public void UpdateLayout()
    {
        TimelineViewState state = _window.State;

        style.left = state.TimeToPixel(Clip.Start);
        style.width = Mathf.Max(2f, state.DurationToPixel(Clip.Duration));

        _label.text = Clip.Name;
        tooltip = $"{Clip.Name}\n{state.FormatTimeWithUnit(Clip.Start)} ~ {state.FormatTimeWithUnit(Clip.End)} ({state.FormatTimeWithUnit(Clip.Duration)})";
        MarkDirtyRepaint();
    }

    public void SetSelected(bool selected)
    {
        EnableInClassList("selected", selected);
    }

    private void OnGenerateVisualContent(MeshGenerationContext context)
    {
        float width = contentRect.width;
        float height = contentRect.height;
        if (width <= 0f || height <= 0f)
            return;

        float pixelsPerSecond = _window.State.pixelsPerSecond;
        Painter2D painter = context.painter2D;

        if (Clip.BlendIn > 0f)
        {
            float blendWidth = Mathf.Min(width, Clip.BlendIn * pixelsPerSecond);
            DrawBlendArea(painter, 0f, blendWidth, height, Clip.BlendInCurve, true);

            // 이 Clip이 앞 Clip 위에 그려지므로 앞 Clip의 블렌드 아웃 곡선도 함께 그린다.
            ClipData source = Track.FindBlendInSource(Clip);
            if (source != null)
                DrawCurveLine(painter, 0f, blendWidth, height, source.BlendOutCurve, false);
        }

        if (Clip.BlendOut > 0f)
        {
            float blendWidth = Mathf.Min(width, Clip.BlendOut * pixelsPerSecond);
            DrawBlendArea(painter, width - blendWidth, width, height, Clip.BlendOutCurve, false);

            // 선택되어 이 Clip이 뒤 Clip 위에 그려질 때도 겹친 구간이 보이도록 뒤 Clip의 블렌드 인 곡선도 그린다.
            ClipData target = Track.FindBlendOutTarget(Clip);
            if (target != null)
                DrawCurveLine(painter, width - blendWidth, width, height, target.BlendInCurve, true);
        }
    }

    /// <summary>
    /// 핸들 가운데에 바깥쪽을 가리키는 삼각형 화살표를 그린다. (왼쪽 핸들 ◀, 오른쪽 핸들 ▶)
    /// </summary>
    private static void DrawHandleArrow(MeshGenerationContext context, Rect rect, bool pointLeft)
    {
        if (rect.width <= 0f || rect.height <= 0f)
            return;

        float centerX = rect.width * 0.5f;
        float centerY = rect.height * 0.5f;
        float halfWidth = Mathf.Min(3f, rect.width * 0.35f);
        float halfHeight = Mathf.Min(5f, rect.height * 0.3f);
        float tip = pointLeft ? centerX - halfWidth : centerX + halfWidth;
        float tail = pointLeft ? centerX + halfWidth : centerX - halfWidth;

        Painter2D painter = context.painter2D;
        painter.fillColor = HandleArrowColor;
        painter.BeginPath();
        painter.MoveTo(new Vector2(tip, centerY));
        painter.LineTo(new Vector2(tail, centerY - halfHeight));
        painter.LineTo(new Vector2(tail, centerY + halfHeight));
        painter.ClosePath();
        painter.Fill();
    }

    /// <summary>
    /// 가중치 곡선 위쪽(가중치가 부족한 부분)을 음영으로 채우고 곡선을 그린다.
    /// </summary>
    private static void DrawBlendArea(Painter2D painter, float x0, float x1, float height, BlendCurveType curve, bool rising)
    {
        painter.fillColor = BlendShadeColor;
        painter.BeginPath();
        painter.MoveTo(new Vector2(x0, 0f));
        for (int i = 0; i <= CurveSteps; i++)
            painter.LineTo(GetCurvePoint(x0, x1, height, curve, rising, i));
        painter.LineTo(new Vector2(x1, 0f));
        painter.ClosePath();
        painter.Fill();

        DrawCurveLine(painter, x0, x1, height, curve, rising);
    }

    private static void DrawCurveLine(Painter2D painter, float x0, float x1, float height, BlendCurveType curve, bool rising)
    {
        painter.lineWidth = 1.5f;
        painter.strokeColor = BlendLineColor;
        painter.BeginPath();
        painter.MoveTo(GetCurvePoint(x0, x1, height, curve, rising, 0));
        for (int i = 1; i <= CurveSteps; i++)
            painter.LineTo(GetCurvePoint(x0, x1, height, curve, rising, i));
        painter.Stroke();
    }

    private static Vector2 GetCurvePoint(float x0, float x1, float height, BlendCurveType curve, bool rising, int step)
    {
        float t = step / (float)CurveSteps;
        float weight = ClipData.EvaluateCurve(curve, rising ? t : 1f - t);
        return new Vector2(Mathf.Lerp(x0, x1, t), height * (1f - weight));
    }
}
