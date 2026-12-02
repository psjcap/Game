#if UNITY_EDITOR
using UnityEditor;
#endif
using System.Threading.Tasks;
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
    
    /// <summary>
    /// 에셋을 비동기로 읽는다. key는 Assets/Datas_Bundle 기준 상대 경로. (LoadAsset과 같음)
    /// 에디터 : AssetDatabase는 동기 로드이므로 LoadAsset 결과를 완료된 Task로 반환한다.
    /// 빌드 : 추후 Addressables로 교체한다. (예: Addressables.LoadAssetAsync&lt;T&gt;(key).Task) 지금은 LoadAsset처럼 null.
    /// </summary>
    public static Task<T> LoadAssetAsync<T>(string key) where T : Object
    {
        return Task.FromResult(LoadAsset<T>(key));
    }
}