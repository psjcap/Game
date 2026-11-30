using System;
using System.Collections.Generic;
using UnityEngine;

public static class GenericUtil
{
    /// <summary>
    /// 컬렉션이 null이거나 원소가 없으면 true.
    /// List, Dictionary, HashSet, Queue, Stack, 배열 등 IReadOnlyCollection&lt;T&gt;를 구현한 모든 타입에 사용 가능.
    /// </summary>
    public static bool IsNullOrEmpty<T>(this IReadOnlyCollection<T> collection)
    {
        return collection == null || collection.Count == 0;
    }
}
