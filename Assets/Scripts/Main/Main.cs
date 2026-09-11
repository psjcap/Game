using UnityEngine;

public class Main : MonoBehaviour
{
    private static Main _instance;
    public Main Instance => _instance;

    public virtual void Awake()
    {
        if (_instance != null)
        {
            DestroyImmediate(gameObject);
            return;
        }

        DontDestroyOnLoad(gameObject);
        _instance = this;
    }
}