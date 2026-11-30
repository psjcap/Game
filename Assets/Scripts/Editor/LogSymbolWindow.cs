using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

/// <summary>
/// 전역 Debug 클래스(Assets/Scripts/Log/Debug.cs)의 레벨별 Scripting Define Symbol(LOG_INFO / LOG_WARNING / LOG_ERROR)을 켜고 끄는 창.
/// 메뉴 Tools/Log Symbols. 현재 활성 빌드 타깃의 Player Settings symbol을 수정한다.
/// 토글은 Apply를 누를 때 한꺼번에 적용한다(symbol이 바뀌면 스크립트를 다시 컴파일하기 때문).
/// </summary>
public class LogSymbolWindow : EditorWindow
{
    private readonly Dictionary<string, bool> _pending = new Dictionary<string, bool>();
    private NamedBuildTarget _loadedTarget;

    [MenuItem("Tools/Log Symbols")]
    private static void Open()
    {
        GetWindow<LogSymbolWindow>("Log Symbols");
    }

    private void OnEnable()
    {
        Reload();
    }

    private void OnFocus()
    {
        Reload();
    }

    private static NamedBuildTarget GetActiveTarget()
    {
        BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
        return NamedBuildTarget.FromBuildTargetGroup(group);
    }

    private static HashSet<string> GetSymbols(NamedBuildTarget target)
    {
        PlayerSettings.GetScriptingDefineSymbols(target, out string[] symbols);
        return new HashSet<string>(symbols);
    }

    /// <summary>
    /// 현재 Player Settings의 symbol 상태로 토글 값을 다시 읽는다.
    /// </summary>
    private void Reload()
    {
        _loadedTarget = GetActiveTarget();
        HashSet<string> symbols = GetSymbols(_loadedTarget);

        _pending.Clear();
        foreach (string symbol in Debug.AllSymbols)
            _pending[symbol] = symbols.Contains(symbol);
    }

    private bool HasChanges()
    {
        HashSet<string> symbols = GetSymbols(_loadedTarget);
        foreach (KeyValuePair<string, bool> pair in _pending)
        {
            if (symbols.Contains(pair.Key) != pair.Value)
                return true;
        }

        return false;
    }

    private void OnGUI()
    {
        // 창이 열린 상태에서 빌드 타깃이 바뀌면 다시 읽는다.
        if (GetActiveTarget() != _loadedTarget)
            Reload();

        EditorGUILayout.LabelField("Build Target", _loadedTarget.TargetName);

        if (EditorApplication.isCompiling)
            EditorGUILayout.HelpBox("컴파일 중입니다.", MessageType.Info);

        EditorGUILayout.Space();

        foreach (string symbol in Debug.AllSymbols)
            _pending[symbol] = EditorGUILayout.ToggleLeft(symbol, _pending[symbol]);

        EditorGUILayout.Space();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Enable All"))
                SetAllPending(true);

            if (GUILayout.Button("Disable All"))
                SetAllPending(false);
        }

        bool hasChanges = HasChanges();
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(!hasChanges || EditorApplication.isCompiling))
            {
                if (GUILayout.Button("Apply"))
                    Apply();
            }

            using (new EditorGUI.DisabledScope(!hasChanges))
            {
                if (GUILayout.Button("Revert"))
                    Reload();
            }
        }
    }

    private void SetAllPending(bool enabled)
    {
        foreach (string symbol in Debug.AllSymbols)
            _pending[symbol] = enabled;
    }

    /// <summary>
    /// 토글 상태를 Player Settings에 적용한다. 로그 symbol 외의 기존 symbol 순서와 값은 유지한다.
    /// </summary>
    private void Apply()
    {
        PlayerSettings.GetScriptingDefineSymbols(_loadedTarget, out string[] current);

        List<string> result = new List<string>(current.Length + Debug.AllSymbols.Length);
        foreach (string symbol in current)
        {
            if (!_pending.ContainsKey(symbol))
                result.Add(symbol);
        }

        foreach (string symbol in Debug.AllSymbols)
        {
            if (_pending[symbol])
                result.Add(symbol);
        }

        PlayerSettings.SetScriptingDefineSymbols(_loadedTarget, result.ToArray());
    }
}
