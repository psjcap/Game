using UnityEditor;
using UnityEngine;

/// <summary>
/// Transform 인스펙터. Position / Rotation / Scale 오른쪽에 각각 리셋 버튼을 붙인다.
/// 모든 값은 로컬 기준이며, 다중 선택 편집과 Undo, 프리팹 오버라이드 표시를 지원한다.
/// Rotation은 Unity 기본 인스펙터처럼 TransformUtils의 인스펙터 회전값(오일러 힌트)으로 표시/편집한다.
/// </summary>
[CustomEditor(typeof(Transform)), CanEditMultipleObjects]
public class TransformInspector : Editor
{
    private const float ResetButtonWidth = 22f;

    private static readonly GUIContent PositionLabel = new GUIContent("Position");
    private static readonly GUIContent RotationLabel = new GUIContent("Rotation");
    private static readonly GUIContent ScaleLabel = new GUIContent("Scale");

    private static GUIContent _resetButtonContent;

    private SerializedProperty _positionProp;
    private SerializedProperty _rotationProp;
    private SerializedProperty _scaleProp;

    private void OnEnable()
    {
        _positionProp = serializedObject.FindProperty("m_LocalPosition");
        _rotationProp = serializedObject.FindProperty("m_LocalRotation");
        _scaleProp = serializedObject.FindProperty("m_LocalScale");
    }

    public override void OnInspectorGUI()
    {
        if (_resetButtonContent == null)
        {
            _resetButtonContent = new GUIContent(EditorGUIUtility.IconContent("Refresh"));
            _resetButtonContent.tooltip = "Reset";
        }

        // Vector3 필드를 라벨과 같은 줄에 그리도록 한다.
        bool prevWideMode = EditorGUIUtility.wideMode;
        EditorGUIUtility.wideMode = true;

        serializedObject.Update();

        DrawVector3Row(_positionProp, PositionLabel, Vector3.zero);
        DrawRotationRow();
        DrawVector3Row(_scaleProp, ScaleLabel, Vector3.one);

        serializedObject.ApplyModifiedProperties();

        EditorGUIUtility.wideMode = prevWideMode;
    }

    /// <summary>
    /// SerializedProperty로 Vector3 필드와 리셋 버튼을 한 줄에 그린다.
    /// </summary>
    private void DrawVector3Row(SerializedProperty prop, GUIContent label, Vector3 resetValue)
    {
        EditorGUILayout.BeginHorizontal();

        EditorGUILayout.PropertyField(prop, label);

        bool isDefault = !prop.hasMultipleDifferentValues && prop.vector3Value == resetValue;
        using (new EditorGUI.DisabledScope(isDefault))
        {
            if (DrawResetButton())
                prop.vector3Value = resetValue;
        }

        EditorGUILayout.EndHorizontal();
    }

    /// <summary>
    /// 인스펙터 회전값(오일러)으로 Rotation 필드와 리셋 버튼을 한 줄에 그린다.
    /// 다중 선택에서 값이 다르면 혼합 값으로 표시하고, 수정한 축만 각 대상에 적용한다.
    /// </summary>
    private void DrawRotationRow()
    {
        Transform first = (Transform)targets[0];
        Vector3 firstEuler = TransformUtils.GetInspectorRotation(first);

        bool isMixed = false;
        bool isDefault = firstEuler == Vector3.zero;
        for (int i = 1; i < targets.Length; i++)
        {
            Vector3 euler = TransformUtils.GetInspectorRotation((Transform)targets[i]);
            if (euler != firstEuler)
                isMixed = true;
            if (euler != Vector3.zero)
                isDefault = false;
        }

        EditorGUILayout.BeginHorizontal();

        // 프리팹 오버라이드 굵은 글씨와 우클릭 메뉴(Revert 등)를 m_LocalRotation 기준으로 표시한다.
        Rect rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
        GUIContent label = EditorGUI.BeginProperty(rect, RotationLabel, _rotationProp);

        EditorGUI.showMixedValue = isMixed;
        EditorGUI.BeginChangeCheck();
        Vector3 newEuler = EditorGUI.Vector3Field(rect, label, firstEuler);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObjects(targets, "Rotate");
            foreach (Object obj in targets)
            {
                Transform tr = (Transform)obj;
                Vector3 euler = TransformUtils.GetInspectorRotation(tr);

                // 혼합 값 상태에서 한 축만 고쳐도 다른 축이 덮이지 않도록 바뀐 축만 반영한다.
                if (!Mathf.Approximately(newEuler.x, firstEuler.x))
                    euler.x = newEuler.x;
                if (!Mathf.Approximately(newEuler.y, firstEuler.y))
                    euler.y = newEuler.y;
                if (!Mathf.Approximately(newEuler.z, firstEuler.z))
                    euler.z = newEuler.z;

                TransformUtils.SetInspectorRotation(tr, euler);
            }
        }
        EditorGUI.showMixedValue = false;

        EditorGUI.EndProperty();

        using (new EditorGUI.DisabledScope(isDefault))
        {
            if (DrawResetButton())
            {
                Undo.RecordObjects(targets, "Reset Rotation");
                foreach (Object obj in targets)
                    TransformUtils.SetInspectorRotation((Transform)obj, Vector3.zero);
            }
        }

        EditorGUILayout.EndHorizontal();
    }

    private static bool DrawResetButton()
    {
        return GUILayout.Button(_resetButtonContent, EditorStyles.miniButton, GUILayout.Width(ResetButtonWidth), GUILayout.Height(EditorGUIUtility.singleLineHeight));
    }
}
