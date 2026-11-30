using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Track과 다른 TrackGroup을 묶는 그룹. 그룹 안에 그룹을 중첩할 수 있다.
/// </summary>
[Serializable]
public class TrackGroup : TimelineItem
{
    public const string ChildrenField = nameof(_children);

    // TrackGroup / TrackData가 섞여 들어가므로 다형성 보존을 위해 SerializeReference 사용.
    [SerializeReference, HideInInspector] private List<TimelineItem> _children = new List<TimelineItem>();
    [SerializeField, HideInInspector] private bool _expanded = true;

    public TrackGroup() : base("Group")
    {
    }

    public List<TimelineItem> Children => _children;

    /// <summary>
    /// 에디터에서 그룹을 펼쳐 보여줄지 여부.
    /// </summary>
    public bool Expanded
    {
        get => _expanded;
        set => _expanded = value;
    }
}
