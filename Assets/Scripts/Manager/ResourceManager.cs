#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

public static class ResourceManager
{
    public static void Init()
    {
    }

    public static T LoadAsset<T>(string key) where T : Object
    {
        if (key.IsNullOrEmpty())
            return null;
        
#if UNITY_EDITOR
        string editorPath = StringUtil.AppendFormat("Assets/Datas_Bundle/{0}", key);
        return AssetDatabase.LoadAssetAtPath<T>(editorPath);
#else
        return null;
#endif
    }
}