using UnityEditor;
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
        
        string editorPath = StringUtil.AppendFormat("Datas_Bundle/{0}", key);
        return AssetDatabase.LoadAssetAtPath<T>(editorPath);
    }
}