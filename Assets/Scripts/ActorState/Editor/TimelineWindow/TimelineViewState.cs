using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// 화면 표시 시간 단위. 내부 저장은 항상 초(float)이고, 표시할 때만 변환한다.
/// </summary>
public enum TimeDisplayMode
{
    Seconds,
    Frame30,
    Frame60,
}

/// <summary>
/// 타임라인 창의 보기 상태(줌, 스크롤, 재생 헤드, 표시 단위, 스냅).
/// 시간(초) ↔ 레인 픽셀 좌표 변환을 담당한다.
/// </summary>
[Serializable]
public class TimelineViewState
{
    public const float MinPixelsPerSecond = 10f;
    public const float MaxPixelsPerSecond = 3000f;

    public const float MinHeaderWidth = 100f;
    public const float DefaultHeaderWidth = 200f;

    /// <summary>
    /// 초 표시 모드에서 스냅 간격(초).
    /// </summary>
    public const float SecondsSnapStep = 0.01f;

    public TimeDisplayMode displayMode = TimeDisplayMode.Frame30;
    public bool snap = true;

    /// <summary>
    /// 왼쪽 Track 헤더 영역 폭(픽셀). 분할선 드래그로 조절한다.
    /// </summary>
    public float headerWidth = DefaultHeaderWidth;

    /// <summary>
    /// 1초당 픽셀 수 (줌).
    /// </summary>
    public float pixelsPerSecond = 100f;

    /// <summary>
    /// 레인 왼쪽 끝에 해당하는 시간(초) (가로 스크롤).
    /// </summary>
    public float scrollTime;

    /// <summary>
    /// 재생 헤드 시간(초).
    /// </summary>
    public float playheadTime;

    /// <summary>
    /// 프레임 표시 모드의 fps. 초 모드이면 0.
    /// </summary>
    public int FrameRate
    {
        get
        {
            switch (displayMode)
            {
                case TimeDisplayMode.Frame30: return 30;
                case TimeDisplayMode.Frame60: return 60;
                default: return 0;
            }
        }
    }

    public bool IsFrameMode => FrameRate > 0;

    public float TimeToPixel(float time)
    {
        return (time - scrollTime) * pixelsPerSecond;
    }

    public float PixelToTime(float pixel)
    {
        return pixel / pixelsPerSecond + scrollTime;
    }

    public float DurationToPixel(float duration)
    {
        return duration * pixelsPerSecond;
    }

    /// <summary>
    /// 스냅이 켜져 있으면 프레임 모드는 1프레임, 초 모드는 SecondsSnapStep 단위로 맞춘다.
    /// </summary>
    public float SnapTime(float time)
    {
        if (!snap)
            return time;

        float step = IsFrameMode ? 1f / FrameRate : SecondsSnapStep;
        return Mathf.Round(time / step) * step;
    }

    /// <summary>
    /// 표시 단위로 변환한 숫자 문자열. (프레임: "45", 초: "1.5")
    /// </summary>
    public string FormatTime(float time)
    {
        if (IsFrameMode)
            return Mathf.RoundToInt(time * FrameRate).ToString(CultureInfo.InvariantCulture);

        return time.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 단위를 붙인 표시 문자열. (프레임: "45f", 초: "1.5s")
    /// </summary>
    public string FormatTimeWithUnit(float time)
    {
        return FormatTime(time) + (IsFrameMode ? "f" : "s");
    }

    /// <summary>
    /// 레인 좌표 pixelX 지점을 고정한 채로 줌한다.
    /// </summary>
    public void ZoomAt(float pixelX, float factor)
    {
        float pivotTime = PixelToTime(pixelX);
        pixelsPerSecond = Mathf.Clamp(pixelsPerSecond * factor, MinPixelsPerSecond, MaxPixelsPerSecond);
        scrollTime = Mathf.Max(0f, pivotTime - pixelX / pixelsPerSecond);
    }

    public void ScrollBy(float pixelDelta)
    {
        scrollTime = Mathf.Max(0f, scrollTime + pixelDelta / pixelsPerSecond);
    }
}
