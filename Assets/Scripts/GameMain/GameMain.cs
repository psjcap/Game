using System.Collections.Generic;
using System.Linq;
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
        // Binary를 ResourceManager로 읽으므로 ResourceManager 다음에 초기화한다.
        DataTableManager.Init();
    }

    private void TestCode()
    {
        TestDataTableSample();
    }

    /// <summary>
    /// DataTable Sample 로딩 테스트. (DataTableManager.Init은 InitManager에서 이미 호출됨)
    /// </summary>
    private void TestDataTableSample()
    {
        // Key 필드(*Id)가 있으므로 IReadOnlyDictionary<int, Sample>.
        IReadOnlyDictionary<int, Sample> table = DataTableManager.Sample;
        Debug.LogFormat("[DataTable Test] Sample {0}개", table.Count);

        foreach (KeyValuePair<int, Sample> pair in table)
        {
            Sample item = pair.Value;
            string tags = string.Join(", ", item.Tags);
            string grid = string.Join(" / ", item.Grid.Select(row => string.Join(",", row)));
            Debug.LogFormat("[DataTable Test] Id={0}, Name=\"{1}\", Type={2}, Price={3}, Weight={4}, Stackable={5}, Tags=[{6}], Grid=[{7}]",
                item.Id, item.Name, item.Type, item.Price, item.Weight, item.Stackable, tags, grid);
        }

        // Key로 한 행 찾기.
        if (table.TryGetValue(1, out Sample sword))
            Debug.LogFormat("[DataTable Test] Id 1 : {0} ({1})", sword.Name, sword.Type);
        else
            Debug.LogError("[DataTable Test] Id 1을 찾지 못했습니다.");
    }
}