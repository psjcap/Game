using System;
using UnityEngine;

/// <summary>
/// 타임라인을 구성하는 모든 요소(Group, Track, Clip)의 공통 부모.
/// 고유 ID와 이름을 가진다. ID는 선택 상태 유지, Undo 이후 객체 재탐색 등에 사용한다.
/// </summary>
[Serializable]
public abstract class TimelineElement
{
    [SerializeField, HideInInspector] private string _id = NewId();
    [SerializeField] private string _name;

    protected TimelineElement(string name)
    {
        _name = name;
    }

    public string Id => _id;

    public string Name
    {
        get => _name;
        set => _name = value;
    }

    public static string NewId()
    {
        return Guid.NewGuid().ToString("N");
    }
}

/// <summary>
/// Group/Track 계층 트리의 노드. TimelineData 루트나 TrackGroup 안에 들어간다.
/// </summary>
[Serializable]
public abstract class TimelineItem : TimelineElement
{
#if UNITY_EDITOR
    // 에디터 전용 상태. 빌드에는 포함되지 않는다. 판정은 TimelineData.IsLocked / IsActive 사용.
    [SerializeField, HideInInspector] private bool _locked;
    [SerializeField, HideInInspector] private bool _muted;
    [SerializeField, HideInInspector] private bool _solo;
#endif

    protected TimelineItem(string name) : base(name)
    {
    }

#if UNITY_EDITOR
    /// <summary>
    /// 자신과 하위 항목 편집 금지.
    /// </summary>
    public bool Locked
    {
        get => _locked;
        set => _locked = value;
    }

    /// <summary>
    /// 자신과 하위 항목 동작 안 함.
    /// </summary>
    public bool Muted
    {
        get => _muted;
        set => _muted = value;
    }

    /// <summary>
    /// Solo 항목이 하나라도 있으면 Solo 항목(과 그 하위)만 동작.
    /// </summary>
    public bool Solo
    {
        get => _solo;
        set => _solo = value;
    }
#endif
}
