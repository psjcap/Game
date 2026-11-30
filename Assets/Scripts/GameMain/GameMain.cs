using UnityEngine;

public class GameMain : MonoBehaviour
{
    protected void Awake()
    {
        Init();
        TestCode();
    }

    protected void Init()
    {
        Debug.SetupLogger();
        InitManager();
    }

    private void InitManager()
    {
        ResourceManager.Init();
    }

    private void TestCode()
    {
    }
}