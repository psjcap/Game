using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 타임라인 편집 데이터의 루트.
/// 루트에는 TrackGroup과 TrackData가 섞여 들어갈 수 있다. (Group 밖 Track 허용)
/// ScriptableObject이므로 Undo, SerializedObject 바인딩, 에셋 저장을 그대로 사용할 수 있다.
/// </summary>
public class TimelineData : ScriptableObject, ISerializationCallbackReceiver
{
    public const string ItemsField = nameof(_items);

    [SerializeReference, HideInInspector] private List<TimelineItem> _items = new List<TimelineItem>();

#if UNITY_EDITOR
    // 상위 Group 수집용 임시 리스트. (메인 스레드 전용)
    private static readonly List<TrackGroup> _ancestorBuffer = new List<TrackGroup>(8);
#endif

    public List<TimelineItem> Items => _items;

    /// <summary>
    /// ID로 Group/Track/Clip을 찾는다. 없으면 null.
    /// </summary>
    public TimelineElement FindElement(string id)
    {
        if (id.IsNullOrEmpty())
            return null;

        return FindElement(_items, id);
    }

    /// <summary>
    /// item이 들어 있는 리스트(루트 또는 부모 Group의 Children)를 찾는다. 없으면 null.
    /// </summary>
    public List<TimelineItem> FindContainingList(TimelineItem item)
    {
        if (item == null)
            return null;

        return FindContainingList(_items, item);
    }

    /// <summary>
    /// clip을 가진 Track을 찾는다. 없으면 null.
    /// </summary>
    public TrackData FindOwnerTrack(ClipData clip)
    {
        if (clip == null)
            return null;

        foreach (TrackData track in EnumerateTracks())
        {
            if (track.Contains(clip))
                return track;
        }
        return null;
    }

    /// <summary>
    /// 계층 전체의 Track을 순회한다.
    /// </summary>
    public IEnumerable<TrackData> EnumerateTracks()
    {
        return EnumerateTracks(_items);
    }

    /// <summary>
    /// item이 ancestor의 하위(자식, 손자 ...)이면 true.
    /// </summary>
    public bool IsDescendantOf(TimelineItem item, TrackGroup ancestor)
    {
        if (item == null || ancestor == null)
            return false;

        foreach (TimelineItem child in ancestor.Children)
        {
            if (child == item)
                return true;

            if (child is TrackGroup group && IsDescendantOf(item, group))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 계층 전체에서 T 타입 항목 개수를 센다.
    /// </summary>
    public int CountItems<T>() where T : TimelineItem
    {
        return CountItems<T>(_items);
    }

    /// <summary>
    /// 요소를 삭제한다. Group을 삭제하면 하위 Group/Track/Clip도 함께 삭제된다.
    /// </summary>
    public bool Remove(TimelineElement element)
    {
        switch (element)
        {
            case ClipData clip:
                TrackData track = FindOwnerTrack(clip);
                return track != null && track.RemoveClip(clip);

            case TimelineItem item:
                List<TimelineItem> list = FindContainingList(item);
                return list != null && list.Remove(item);
        }
        return false;
    }

    /// <summary>
    /// mute/solo를 반영해 item이 동작하는지 여부.
    /// 자신이나 상위 Group이 mute면 false. Solo 항목이 있으면 자신/상위가 Solo이거나 하위에 Solo가 있을 때만 true.
    /// 에디터가 아니면(빌드) 항상 true.
    /// </summary>
    public bool IsActive(TimelineItem item)
    {
#if UNITY_EDITOR
        if (item == null || !CollectAncestors(item))
            return false;

        bool muted = item.Muted;
        bool soloInChain = item.Solo;
        foreach (TrackGroup ancestor in _ancestorBuffer)
        {
            muted |= ancestor.Muted;
            soloInChain |= ancestor.Solo;
        }
        _ancestorBuffer.Clear();

        if (muted)
            return false;

        if (soloInChain || !HasSolo(_items))
            return true;

        return item is TrackGroup group && HasSolo(group.Children);
#else
        return true;
#endif
    }

#if UNITY_EDITOR
    /// <summary>
    /// 자신 또는 상위 Group이 lock이면 true. Clip은 소속 Track 기준.
    /// </summary>
    public bool IsLocked(TimelineElement element)
    {
        TimelineItem item = element is ClipData clip ? FindOwnerTrack(clip) : element as TimelineItem;
        if (item == null || !CollectAncestors(item))
            return false;

        bool locked = item.Locked;
        foreach (TrackGroup ancestor in _ancestorBuffer)
            locked |= ancestor.Locked;
        _ancestorBuffer.Clear();

        return locked;
    }

    /// <summary>
    /// 하위(자식, 손자 ...)에 lock된 항목이 있으면 true.
    /// </summary>
    public bool HasLockedDescendant(TimelineItem item)
    {
        return item is TrackGroup group && HasLocked(group.Children);
    }

    /// <summary>
    /// item의 상위 Group들을 _ancestorBuffer에 채운다. item을 찾지 못하면 false.
    /// </summary>
    private bool CollectAncestors(TimelineItem item)
    {
        _ancestorBuffer.Clear();
        return CollectAncestors(_items, item);
    }

    private static bool CollectAncestors(List<TimelineItem> items, TimelineItem target)
    {
        foreach (TimelineItem item in items)
        {
            if (item == target)
                return true;

            if (item is TrackGroup group)
            {
                _ancestorBuffer.Add(group);
                if (CollectAncestors(group.Children, target))
                    return true;
                _ancestorBuffer.RemoveAt(_ancestorBuffer.Count - 1);
            }
        }
        return false;
    }

    private static bool HasSolo(List<TimelineItem> items)
    {
        foreach (TimelineItem item in items)
        {
            if (item == null)
                continue;

            if (item.Solo || (item is TrackGroup group && HasSolo(group.Children)))
                return true;
        }
        return false;
    }

    private static bool HasLocked(List<TimelineItem> items)
    {
        foreach (TimelineItem item in items)
        {
            if (item == null)
                continue;

            if (item.Locked || (item is TrackGroup group && HasLocked(group.Children)))
                return true;
        }
        return false;
    }
#endif

    /// <summary>
    /// 모든 Track의 블렌드 구간을 다시 계산한다.
    /// </summary>
    public void RefreshAllBlends()
    {
        foreach (TrackData track in EnumerateTracks())
            track.RefreshBlends();
    }

    public void OnBeforeSerialize()
    {
    }

    public void OnAfterDeserialize()
    {
        // 블렌드 길이는 저장하지 않으므로 Undo/로드/인스펙터 수정 등으로 역직렬화된 뒤 다시 계산한다.
        RefreshAllBlends();
    }

    private static TimelineElement FindElement(List<TimelineItem> items, string id)
    {
        foreach (TimelineItem item in items)
        {
            if (item == null)
                continue;

            if (item.Id == id)
                return item;

            if (item is TrackGroup group)
            {
                TimelineElement found = FindElement(group.Children, id);
                if (found != null)
                    return found;
            }
            else if (item is TrackData track)
            {
                foreach (ClipData clip in track.Clips)
                {
                    if (clip != null && clip.Id == id)
                        return clip;
                }
            }
        }
        return null;
    }

    private static List<TimelineItem> FindContainingList(List<TimelineItem> items, TimelineItem target)
    {
        if (items.Contains(target))
            return items;

        foreach (TimelineItem item in items)
        {
            if (item is TrackGroup group)
            {
                List<TimelineItem> found = FindContainingList(group.Children, target);
                if (found != null)
                    return found;
            }
        }
        return null;
    }

    private static IEnumerable<TrackData> EnumerateTracks(List<TimelineItem> items)
    {
        foreach (TimelineItem item in items)
        {
            if (item is TrackData track)
            {
                yield return track;
            }
            else if (item is TrackGroup group)
            {
                foreach (TrackData child in EnumerateTracks(group.Children))
                    yield return child;
            }
        }
    }

    private static int CountItems<T>(List<TimelineItem> items) where T : TimelineItem
    {
        int count = 0;
        foreach (TimelineItem item in items)
        {
            if (item is T)
                count++;

            if (item is TrackGroup group)
                count += CountItems<T>(group.Children);
        }
        return count;
    }
}
