using System.Collections.Generic;
using UnityEngine;

public static class TransformUtil
{
    /// <summary>
    /// Transform의 GameObject에서 T 컴포넌트를 찾고, 없으면 새로 추가한다.
    /// 찾았거나 추가한 컴포넌트를 반환하며, tr이 null이면 null을 반환한다.
    /// </summary>
    public static T GetOrAddComponent<T>(this Transform tr) where T : Component
    {
        if (tr == null)
            return null;

        return tr.TryGetComponent(out T comp) ? comp : tr.gameObject.AddComponent<T>();
    }

    private static readonly Queue<Transform> _findQueue = new Queue<Transform>(64);

    /// <summary>
    /// 모든 하위 계층(자식, 손자 ...)에서 이름이 name인 Transform을 너비 우선(Queue)으로 찾는다.
    /// 얕은 계층부터 검사하므로 이름이 같은 오브젝트가 여러 개면 가장 위 계층의 것을 반환한다.
    /// 비활성 오브젝트도 포함하며, 자기 자신은 검사하지 않는다. 없거나 tr/name이 null이면 null을 반환한다.
    /// (Unity의 Transform에 Obsolete 처리된 인스턴스 메서드 FindChild가 남아 있어, 확장 메서드가 가려지지 않도록 이름을 달리한다.)
    /// </summary>
    public static Transform FindChildByName(this Transform tr, string name)
    {
        if (tr == null || name == null)
            return null;

        _findQueue.Clear();
        _findQueue.Enqueue(tr);

        Transform result = null;
        while (_findQueue.Count > 0)
        {
            Transform current = _findQueue.Dequeue();
            for (int i = 0; i < current.childCount; i++)
            {
                Transform child = current.GetChild(i);
                if (child.name == name)
                {
                    result = child;
                    break;
                }

                _findQueue.Enqueue(child);
            }

            if (result != null)
                break;
        }

        // 다음 호출 전까지 Transform 참조를 붙잡고 있지 않도록 비운다.
        _findQueue.Clear();
        return result;
    }
}