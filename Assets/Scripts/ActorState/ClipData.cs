using System;
using UnityEngine;

/// <summary>
/// 블렌드 구간의 가중치 곡선 종류.
/// </summary>
public enum BlendCurveType
{
    Linear,
    EaseInOut,
}

/// <summary>
/// Track 안에 배치되는 Clip. 시간은 초 단위로 저장한다.
/// 기능별 Clip은 이 클래스를 상속해서 만든다. (상속 클래스는 매개변수 없는 public 생성자가 필요하다)
/// 블렌드 길이는 저장하지 않고, 같은 Track의 이웃 Clip과 겹친 구간으로 TrackData가 계산한다.
/// </summary>
[Serializable]
public class ClipData : TimelineElement
{
    /// <summary>
    /// Clip의 최소 길이(초).
    /// </summary>
    public const float MinDuration = 1f / 60f;

    [SerializeField, Min(0f)] private float _start;
    [SerializeField, Min(MinDuration)] private float _duration = 1f;
    [SerializeField] private BlendCurveType _blendInCurve = BlendCurveType.Linear;
    [SerializeField] private BlendCurveType _blendOutCurve = BlendCurveType.Linear;

    [NonSerialized] private float _blendIn;
    [NonSerialized] private float _blendOut;

    public ClipData() : base("Clip")
    {
    }

    /// <summary>
    /// 시작 시간(초).
    /// </summary>
    public float Start
    {
        get => _start;
        set => _start = Mathf.Max(0f, value);
    }

    /// <summary>
    /// 길이(초).
    /// </summary>
    public float Duration
    {
        get => _duration;
        set => _duration = Mathf.Max(MinDuration, value);
    }

    /// <summary>
    /// 끝 시간(초).
    /// </summary>
    public float End => _start + _duration;

#if UNITY_EDITOR
    /// <summary>
    /// 타임라인에서 Clip을 표시할 색상. 저장하지 않는 에디터 전용 값이다.
    /// 상속 클래스에서 override해 Clip 종류별 색상을 정한다. (override도 #if UNITY_EDITOR로 감싸야 한다)
    /// </summary>
    public virtual Color ClipColor => new Color(72f / 255f, 110f / 255f, 150f / 255f);
#endif

    public BlendCurveType BlendInCurve
    {
        get => _blendInCurve;
        set => _blendInCurve = value;
    }

    public BlendCurveType BlendOutCurve
    {
        get => _blendOutCurve;
        set => _blendOutCurve = value;
    }

    /// <summary>
    /// 앞 Clip과 겹친 블렌드 인 길이(초). TrackData.RefreshBlends()가 갱신한다.
    /// </summary>
    public float BlendIn
    {
        get => _blendIn;
        internal set => _blendIn = value;
    }

    /// <summary>
    /// 뒤 Clip과 겹친 블렌드 아웃 길이(초). TrackData.RefreshBlends()가 갱신한다.
    /// </summary>
    public float BlendOut
    {
        get => _blendOut;
        internal set => _blendOut = value;
    }

    /// <summary>
    /// Clip 시작 기준 시간(localTime, 초)에서의 블렌드 가중치(0~1)를 반환한다.
    /// </summary>
    public float GetBlendWeight(float localTime)
    {
        if (localTime < 0f || localTime > _duration)
            return 0f;

        if (_blendIn > 0f && localTime < _blendIn)
            return EvaluateCurve(_blendInCurve, localTime / _blendIn);

        float outStart = _duration - _blendOut;
        if (_blendOut > 0f && localTime > outStart)
            return EvaluateCurve(_blendOutCurve, (_duration - localTime) / _blendOut);

        return 1f;
    }

    /// <summary>
    /// 블렌드 곡선을 t(0~1)에서 평가한다. 0에서 0, 1에서 1인 증가 곡선.
    /// </summary>
    public static float EvaluateCurve(BlendCurveType curve, float t)
    {
        t = Mathf.Clamp01(t);
        switch (curve)
        {
            case BlendCurveType.EaseInOut:
                return t * t * (3f - 2f * t);
            default:
                return t;
        }
    }
}
