using System;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// UnityEngine.Debug를 가리는(shadowing) 전역 Debug 클래스. 기존처럼 Debug.Log(...)로 쓰면 이 클래스가 호출된다.
/// C#은 using으로 가져온 타입보다 전역 네임스페이스의 타입을 먼저 찾으므로, using UnityEngine; 이 있어도 이 클래스가 선택된다.
/// (단, namespace 블록 안에 using UnityEngine; 을 쓴 파일은 UnityEngine.Debug가 선택되니 using은 파일 맨 위에 둔다.)
///
/// 에디터(UNITY_EDITOR)에서는 symbol과 무관하게 모든 로그가 항상 출력된다.
/// 빌드에서는 레벨별 Scripting Define Symbol이 있을 때만 컴파일된다. symbol이 없으면 [Conditional]에 의해 호출 코드 자체가 빠진다(인자 계산도 하지 않는다).
/// - LOG_INFO    : Log, LogFormat
/// - LOG_WARNING : LogWarning, LogWarningFormat
/// - LOG_ERROR   : LogError, LogErrorFormat, LogException, LogAssertion, LogAssertionFormat
/// Assert / DrawLine 등 나머지는 UnityEngine.Debug와 똑같이 동작한다.
/// symbol은 메뉴 Tools/Log Symbols 창이나 Project Settings > Player > Scripting Define Symbols에서 켠다.
/// 콘솔에서 Strip logging callstack을 켜면 콜스택에서 이 클래스의 함수 줄만 빠지고, 더블클릭 시 호출한 곳으로 이동하도록 로그 함수에 [HideInCallstack]을 붙인다.
/// </summary>
public static class Debug
{
    /// <summary>
    /// Log / LogFormat을 켜는 symbol.
    /// </summary>
    public const string SymbolInfo = "LOG_INFO";

    /// <summary>
    /// LogWarning / LogWarningFormat을 켜는 symbol.
    /// </summary>
    public const string SymbolWarning = "LOG_WARNING";

    /// <summary>
    /// LogError / LogErrorFormat / LogException / LogAssertion을 켜는 symbol.
    /// </summary>
    public const string SymbolError = "LOG_ERROR";

    /// <summary>
    /// 에디터에서 symbol과 무관하게 로그를 항상 켜기 위한 symbol. ([Conditional]은 여러 개면 OR로 동작한다.)
    /// </summary>
    private const string SymbolEditor = "UNITY_EDITOR";

    /// <summary>
    /// 모든 로그 symbol. (에디터 창에서 목록으로 사용한다.)
    /// </summary>
    public static readonly string[] AllSymbols = { SymbolInfo, SymbolWarning, SymbolError };

    /// <summary>
    /// 현재 로그 symbol 상태에 맞춰 Unity 기본 Logger(unityLogger)의 출력 필터를 설정한다.
    /// 이 Debug 클래스를 거치지 않는 로그(패키지, DLL, asmdef 어셈블리의 UnityEngine.Debug 호출)를 런타임에 거르기 위한 것이다.
    /// 앱 시작 시 한 번 호출한다. 에디터에서는 symbol과 무관하게 전부 출력하도록 설정한다.
    /// 빌드에서 unityLogger는 "이 레벨 이상만 출력" 방식이라, 켜진 symbol 중 가장 낮은 레벨을 기준으로 한다.
    /// - LOG_INFO 있음    : 전부 출력
    /// - LOG_WARNING 있음 : Warning / Assert / Error / Exception 출력
    /// - LOG_ERROR만 있음 : Assert / Error / Exception 출력
    /// - 모두 없음        : Error / Exception 출력 (unityLogger로는 Exception만 남기는 설정이 없어 Error가 최소 단위다)
    /// 로그 출력 자체(logEnabled)는 항상 켠다.
    /// 예) LOG_INFO만 켜고 LOG_ERROR를 끈 경우, 이 클래스의 LogError는 빠지지만 외부 코드의 Error는 출력된다.
    /// </summary>
    public static void SetupLogger()
    {
        ILogger logger = UnityEngine.Debug.unityLogger;
        logger.logEnabled = true;

#if UNITY_EDITOR || LOG_INFO
        logger.filterLogType = LogType.Log;
#elif LOG_WARNING
        logger.filterLogType = LogType.Warning;
#elif LOG_ERROR
        logger.filterLogType = LogType.Assert;
#else
        logger.filterLogType = LogType.Error;
#endif
    }

    #region 속성 (UnityEngine.Debug 그대로)

    public static ILogger unityLogger => UnityEngine.Debug.unityLogger;

    public static bool isDebugBuild => UnityEngine.Debug.isDebugBuild;

    public static bool developerConsoleEnabled
    {
        get => UnityEngine.Debug.developerConsoleEnabled;
        set => UnityEngine.Debug.developerConsoleEnabled = value;
    }

    public static bool developerConsoleVisible
    {
        get => UnityEngine.Debug.developerConsoleVisible;
        set => UnityEngine.Debug.developerConsoleVisible = value;
    }

    #endregion

    #region Log (LOG_INFO)

    [Conditional(SymbolInfo), Conditional(SymbolEditor), HideInCallstack]
    public static void Log(object message)
    {
        UnityEngine.Debug.Log(message);
    }

    [Conditional(SymbolInfo), Conditional(SymbolEditor), HideInCallstack]
    public static void Log(object message, Object context)
    {
        UnityEngine.Debug.Log(message, context);
    }

    [Conditional(SymbolInfo), Conditional(SymbolEditor), HideInCallstack]
    public static void LogFormat(string format, params object[] args)
    {
        UnityEngine.Debug.LogFormat(format, args);
    }

    [Conditional(SymbolInfo), Conditional(SymbolEditor), HideInCallstack]
    public static void LogFormat(Object context, string format, params object[] args)
    {
        UnityEngine.Debug.LogFormat(context, format, args);
    }

    #endregion

    #region LogWarning (LOG_WARNING)

    [Conditional(SymbolWarning), Conditional(SymbolEditor), HideInCallstack]
    public static void LogWarning(object message)
    {
        UnityEngine.Debug.LogWarning(message);
    }

    [Conditional(SymbolWarning), Conditional(SymbolEditor), HideInCallstack]
    public static void LogWarning(object message, Object context)
    {
        UnityEngine.Debug.LogWarning(message, context);
    }

    [Conditional(SymbolWarning), Conditional(SymbolEditor), HideInCallstack]
    public static void LogWarningFormat(string format, params object[] args)
    {
        UnityEngine.Debug.LogWarningFormat(format, args);
    }

    [Conditional(SymbolWarning), Conditional(SymbolEditor), HideInCallstack]
    public static void LogWarningFormat(Object context, string format, params object[] args)
    {
        UnityEngine.Debug.LogWarningFormat(context, format, args);
    }

    #endregion

    #region LogError / LogException / LogAssertion (LOG_ERROR)

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogError(object message)
    {
        UnityEngine.Debug.LogError(message);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogError(object message, Object context)
    {
        UnityEngine.Debug.LogError(message, context);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogErrorFormat(string format, params object[] args)
    {
        UnityEngine.Debug.LogErrorFormat(format, args);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogErrorFormat(Object context, string format, params object[] args)
    {
        UnityEngine.Debug.LogErrorFormat(context, format, args);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogException(Exception exception)
    {
        UnityEngine.Debug.LogException(exception);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogException(Exception exception, Object context)
    {
        UnityEngine.Debug.LogException(exception, context);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogAssertion(object message)
    {
        UnityEngine.Debug.LogAssertion(message);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogAssertion(object message, Object context)
    {
        UnityEngine.Debug.LogAssertion(message, context);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogAssertionFormat(string format, params object[] args)
    {
        UnityEngine.Debug.LogAssertionFormat(format, args);
    }

    [Conditional(SymbolError), Conditional(SymbolEditor), HideInCallstack]
    public static void LogAssertionFormat(Object context, string format, params object[] args)
    {
        UnityEngine.Debug.LogAssertionFormat(context, format, args);
    }

    #endregion

    #region Assert (UnityEngine.Debug와 같이 UNITY_ASSERTIONS 기준)

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition)
    {
        UnityEngine.Debug.Assert(condition);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition, Object context)
    {
        UnityEngine.Debug.Assert(condition, context);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition, object message)
    {
        UnityEngine.Debug.Assert(condition, message);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition, string message)
    {
        UnityEngine.Debug.Assert(condition, message);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition, object message, Object context)
    {
        UnityEngine.Debug.Assert(condition, message, context);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void Assert(bool condition, string message, Object context)
    {
        UnityEngine.Debug.Assert(condition, message, context);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void AssertFormat(bool condition, string format, params object[] args)
    {
        UnityEngine.Debug.AssertFormat(condition, format, args);
    }

    [Conditional("UNITY_ASSERTIONS"), HideInCallstack]
    public static void AssertFormat(bool condition, Object context, string format, params object[] args)
    {
        UnityEngine.Debug.AssertFormat(condition, context, format, args);
    }

    #endregion

    #region DrawLine / DrawRay / 기타 (UnityEngine.Debug 그대로)

    public static void DrawLine(Vector3 start, Vector3 end)
    {
        UnityEngine.Debug.DrawLine(start, end);
    }

    public static void DrawLine(Vector3 start, Vector3 end, Color color)
    {
        UnityEngine.Debug.DrawLine(start, end, color);
    }

    public static void DrawLine(Vector3 start, Vector3 end, Color color, float duration)
    {
        UnityEngine.Debug.DrawLine(start, end, color, duration);
    }

    public static void DrawLine(Vector3 start, Vector3 end, Color color, float duration, bool depthTest)
    {
        UnityEngine.Debug.DrawLine(start, end, color, duration, depthTest);
    }

    public static void DrawRay(Vector3 start, Vector3 dir)
    {
        UnityEngine.Debug.DrawRay(start, dir);
    }

    public static void DrawRay(Vector3 start, Vector3 dir, Color color)
    {
        UnityEngine.Debug.DrawRay(start, dir, color);
    }

    public static void DrawRay(Vector3 start, Vector3 dir, Color color, float duration)
    {
        UnityEngine.Debug.DrawRay(start, dir, color, duration);
    }

    public static void DrawRay(Vector3 start, Vector3 dir, Color color, float duration, bool depthTest)
    {
        UnityEngine.Debug.DrawRay(start, dir, color, duration, depthTest);
    }

    public static void Break()
    {
        UnityEngine.Debug.Break();
    }

    public static void DebugBreak()
    {
        UnityEngine.Debug.DebugBreak();
    }

    public static void ClearDeveloperConsole()
    {
        UnityEngine.Debug.ClearDeveloperConsole();
    }

    #endregion
}
