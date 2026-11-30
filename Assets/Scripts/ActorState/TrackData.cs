using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Clip들을 담는 Track.
/// 같은 Track 안에서 이웃한 두 Clip이 겹치면 겹친 구간이 블렌드 구간이 된다.
/// 허용하지 않는 배치: 한 Clip이 다른 Clip을 완전히 덮는 경우, 세 Clip이 한 지점에서 겹치는 경우.
/// (추후 TrackType으로 넣을 수 있는 Clip 종류를 제한할 예정)
/// </summary>
[Serializable]
public class TrackData : TimelineItem
{
    public const string ClipsField = nameof(_clips);

    /// <summary>
    /// 겹침 판정 시 무시하는 시간 오차(초).
    /// </summary>
    public const float TimeEpsilon = 0.0001f;

    // ClipData 상속 클래스의 필드까지 보존하기 위해 SerializeReference 사용.
    // 리스트 순서는 추가 순서이며 시간 순으로 정렬하지 않는다. (SerializedProperty 경로 유지 목적)
    [SerializeReference, HideInInspector] private List<ClipData> _clips = new List<ClipData>();

    // 시간 순 정렬용 임시 리스트. (메인 스레드 전용)
    private static readonly List<ClipData> _sortedBuffer = new List<ClipData>(32);

    public TrackData() : base("Track")
    {
    }

    public IReadOnlyList<ClipData> Clips => _clips;

    public void AddClip(ClipData clip)
    {
        if (clip == null)
            return;

        _clips.Add(clip);
        RefreshBlends();
    }

    public bool RemoveClip(ClipData clip)
    {
        if (!_clips.Remove(clip))
            return false;

        RefreshBlends();
        return true;
    }

    public bool Contains(ClipData clip)
    {
        return _clips.Contains(clip);
    }

    /// <summary>
    /// 모든 Clip 중 가장 늦은 끝 시간(초). Clip이 없으면 0.
    /// </summary>
    public float GetEndTime()
    {
        float end = 0f;
        foreach (ClipData clip in _clips)
        {
            if (clip != null)
                end = Mathf.Max(end, clip.End);
        }
        return end;
    }

    /// <summary>
    /// 현재 Clip 배치가 블렌드 규칙을 만족하는지 검사한다.
    /// </summary>
    public bool IsValidLayout()
    {
        FillSortedBuffer();

        bool valid = true;
        for (int i = 0; i < _sortedBuffer.Count && valid; i++)
        {
            ClipData current = _sortedBuffer[i];

            if (i + 1 < _sortedBuffer.Count)
            {
                ClipData next = _sortedBuffer[i + 1];
                bool overlapped = next.Start < current.End - TimeEpsilon;
                if (overlapped)
                {
                    // 시작이 같거나, 뒤 Clip이 앞 Clip 안에 완전히 들어가면 블렌드 구간을 정할 수 없다.
                    if (next.Start <= current.Start + TimeEpsilon || next.End <= current.End + TimeEpsilon)
                        valid = false;
                }
            }

            // 세 Clip이 한 지점에서 겹침.
            if (i + 2 < _sortedBuffer.Count && _sortedBuffer[i + 2].Start < current.End - TimeEpsilon)
                valid = false;
        }

        _sortedBuffer.Clear();
        return valid;
    }

    /// <summary>
    /// 이웃 Clip 간 겹친 구간으로 각 Clip의 BlendIn/BlendOut 길이를 다시 계산한다.
    /// </summary>
    public void RefreshBlends()
    {
        foreach (ClipData clip in _clips)
        {
            if (clip == null)
                continue;

            clip.BlendIn = 0f;
            clip.BlendOut = 0f;
        }

        FillSortedBuffer();
        for (int i = 0; i + 1 < _sortedBuffer.Count; i++)
        {
            ClipData current = _sortedBuffer[i];
            ClipData next = _sortedBuffer[i + 1];

            float overlap = current.End - next.Start;
            if (overlap <= TimeEpsilon)
                continue;

            overlap = Mathf.Min(overlap, current.Duration, next.Duration);
            current.BlendOut = overlap;
            next.BlendIn = overlap;
        }
        _sortedBuffer.Clear();
    }

    /// <summary>
    /// clip의 블렌드 아웃 구간과 겹친 뒤 Clip을 반환한다. 없으면 null.
    /// </summary>
    public ClipData FindBlendOutTarget(ClipData clip)
    {
        if (clip == null || clip.BlendOut <= 0f)
            return null;

        foreach (ClipData other in _clips)
        {
            if (other == null || other == clip)
                continue;

            if (other.Start > clip.Start && other.Start < clip.End - TimeEpsilon)
                return other;
        }
        return null;
    }

    /// <summary>
    /// clip의 블렌드 인 구간과 겹친 앞 Clip을 반환한다. 없으면 null.
    /// </summary>
    public ClipData FindBlendInSource(ClipData clip)
    {
        if (clip == null || clip.BlendIn <= 0f)
            return null;

        foreach (ClipData other in _clips)
        {
            if (other == null || other == clip)
                continue;

            if (other.Start < clip.Start && other.End > clip.Start + TimeEpsilon)
                return other;
        }
        return null;
    }

    private void FillSortedBuffer()
    {
        _sortedBuffer.Clear();
        foreach (ClipData clip in _clips)
        {
            if (clip != null)
                _sortedBuffer.Add(clip);
        }

        _sortedBuffer.Sort((a, b) =>
        {
            int result = a.Start.CompareTo(b.Start);
            return result != 0 ? result : a.End.CompareTo(b.End);
        });
    }
}
