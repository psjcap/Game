using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 선택한 Group/Track/Clip의 속성 편집 패널.
/// SerializedProperty를 순회해 PropertyField를 만들므로 ClipData 상속 클래스의 필드도 자동으로 표시된다.
/// </summary>
public class TimelineInspectorView : VisualElement
{
    private readonly TimelineWindow _window;
    private readonly Label _title;
    private readonly VisualElement _fields;
    private readonly Label _info;
    private string _targetId;

    public TimelineInspectorView(TimelineWindow window)
    {
        _window = window;
        AddToClassList("timeline-inspector");

        _title = new Label();
        _title.AddToClassList("timeline-inspector-title");
        Add(_title);

        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.style.flexGrow = 1f;
        Add(scroll);

        _fields = new VisualElement();
        scroll.Add(_fields);

        _info = new Label();
        _info.AddToClassList("timeline-inspector-info");
        scroll.Add(_info);

        SetTarget(null);
    }

    public void SetTarget(TimelineElement element)
    {
        _fields.Unbind();
        _fields.Clear();
        _targetId = element?.Id;

        if (element == null)
        {
            _title.text = "No Selection";
            RefreshInfo();
            return;
        }

        _title.text = ObjectNames.NicifyVariableName(element.GetType().Name);

        SerializedObject serializedObject = _window.SerializedData;
        serializedObject.Update();

        if (!TryGetPropertyPath(_window.Data, element.Id, out string path))
            return;

        SerializedProperty property = serializedObject.FindProperty(path);
        if (property == null)
            return;

        SerializedProperty iterator = property.Copy();
        SerializedProperty end = property.GetEndProperty();
        bool enterChildren = true;
        while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
        {
            enterChildren = false;
            _fields.Add(new PropertyField(iterator.Copy()));
        }

        _fields.Bind(serializedObject);
        _fields.SetEnabled(_window.CanEdit(element));
        RefreshInfo();
    }

    /// <summary>
    /// Clip의 시간 정보를 현재 표시 단위로 보여준다.
    /// </summary>
    public void RefreshInfo()
    {
        if (!(_window.Data.FindElement(_targetId) is ClipData clip))
        {
            _info.style.display = DisplayStyle.None;
            return;
        }

        TimelineViewState state = _window.State;
        _info.style.display = DisplayStyle.Flex;
        _info.text =
            $"Start {state.FormatTimeWithUnit(clip.Start)}   End {state.FormatTimeWithUnit(clip.End)}   Duration {state.FormatTimeWithUnit(clip.Duration)}\n" +
            $"Blend In {state.FormatTimeWithUnit(clip.BlendIn)}   Blend Out {state.FormatTimeWithUnit(clip.BlendOut)}";
    }

    /// <summary>
    /// ID에 해당하는 요소의 SerializedProperty 경로를 만든다.
    /// 예: _items.Array.data[0]._children.Array.data[1]._clips.Array.data[2]
    /// </summary>
    private static bool TryGetPropertyPath(TimelineData data, string id, out string path)
    {
        return TryGetPropertyPath(data.Items, TimelineData.ItemsField, id, out path);
    }

    private static bool TryGetPropertyPath(List<TimelineItem> items, string listPath, string id, out string path)
    {
        for (int i = 0; i < items.Count; i++)
        {
            TimelineItem item = items[i];
            if (item == null)
                continue;

            string itemPath = $"{listPath}.Array.data[{i}]";
            if (item.Id == id)
            {
                path = itemPath;
                return true;
            }

            if (item is TrackGroup group &&
                TryGetPropertyPath(group.Children, $"{itemPath}.{TrackGroup.ChildrenField}", id, out path))
            {
                return true;
            }

            if (item is TrackData track)
            {
                for (int j = 0; j < track.Clips.Count; j++)
                {
                    ClipData clip = track.Clips[j];
                    if (clip != null && clip.Id == id)
                    {
                        path = $"{itemPath}.{TrackData.ClipsField}.Array.data[{j}]";
                        return true;
                    }
                }
            }
        }

        path = null;
        return false;
    }
}
