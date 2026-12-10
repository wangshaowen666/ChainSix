/*--------------------------------------------------------------
 * File: GameFrameworkEntry.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/11/11 11:29:18 
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;

/// <summary>
/// 规避GF框架很多空的Update调用，采用按需注册的形式
/// </summary>
public class UpdateMgr : ManagerBase
{
    private readonly List<UpdateCallbackEntry> _updateList = new();
    private readonly List<UpdateCallbackEntry> _pendingAdds = new();
    // 待加入项存原下标，分发项存按位取反后的下标，注销时可以直接清掉对应槽位。
    private readonly Dictionary<IUpdateable, int> _registered = new();
    private bool _hasRemovals;

#if STATS_ON && UNITY_EDITOR
    private readonly Unity.Profiling.ProfilerMarker _updateMarker = new ("WGame.Update");
#endif

    public void RegisterUpdate(IUpdateable updateable, bool sceneScoped = true)
    {
        if (_registered.ContainsKey(updateable))
        {
            Log.Error("重复注册 Updateable:", updateable.GetType().Name);
            return;
        }

        int index = _pendingAdds.Count;
        // 缓存优先级，归并时只比较注册数据。
        var entry = new UpdateCallbackEntry(updateable, updateable.Priority, sceneScoped);
        _registered.Add(updateable, index);
        _pendingAdds.Add(entry);
    }

    public void UnRegisterUpdate(IUpdateable updateable)
    {
        if (!_registered.Remove(updateable, out int index))
            return;

        if (index < 0)
        {
            _updateList[~index] = default;
            _hasRemovals = true;
        }
        else
        {
            _pendingAdds[index] = default;
        }
    }

    public void MyUpdate(float deltaTime, float realDeltaTime)
    {
        if (_hasRemovals || _pendingAdds.Count > 0)
            ApplyPendingChanges();

#if STATS_ON && UNITY_EDITOR
        using var updateScope = _updateMarker.Auto();
#endif
        for (int i = 0, count = _updateList.Count; i < count; i++)
        {
            var updateable = _updateList[i].Updateable;
            if (updateable == null)
                continue;

            try
            {
                updateable.MyUpdate(deltaTime, realDeltaTime);
            }
            catch (Exception ex)
            {
                Log.Error("Updateable 执行异常:", updateable.GetType().Name, ex);
            }
        }
    }

    public override void OnSceneExit(string sceneNm)
    {
        UnregisterSceneUpdates(_updateList);
        UnregisterSceneUpdates(_pendingAdds);
    }

    private void UnregisterSceneUpdates(List<UpdateCallbackEntry> entries)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.SceneScoped)
                UnRegisterUpdate(entry.Updateable);
        }
    }

    private void ApplyPendingChanges()
    {
        if (_hasRemovals)
            RemoveInactiveUpdates();

        _pendingAdds.RemoveAll(static entry => entry.Updateable == null);
        if (_pendingAdds.Count == 0)
            return;

        if (_pendingAdds.Count > 1)
            _pendingAdds.Sort();

        MergePendingAdds();
        _pendingAdds.Clear();
    }

    private void RemoveInactiveUpdates()
    {
        int keptCount = 0;
        for (int i = 0; i < _updateList.Count; i++)
        {
            var entry = _updateList[i];
            if (entry.Updateable == null)
                continue;

            if (keptCount != i)
                SetActiveEntry(keptCount, entry);
            keptCount++;
        }
        _updateList.RemoveRange(keptCount, _updateList.Count - keptCount);
        _hasRemovals = false;
    }

    private void MergePendingAdds()
    {
        int existingIndex = _updateList.Count - 1;
        _updateList.AddRange(_pendingAdds);
        if (existingIndex < 0 || _updateList[existingIndex].Priority >= _pendingAdds[0].Priority)
        {
            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                _registered[_pendingAdds[i].Updateable] = ~(existingIndex + 1 + i);
            }
            return;
        }

        // 从尾部归并可复用分发列表空间。同优先级先写新增项，让旧项留在前面。
        int writeIndex = _updateList.Count - 1;
        for (int pendingIndex = _pendingAdds.Count - 1; pendingIndex >= 0; pendingIndex--)
        {
            var pending = _pendingAdds[pendingIndex];
            while (existingIndex >= 0 && _updateList[existingIndex].Priority < pending.Priority)
            {
                SetActiveEntry(writeIndex--, _updateList[existingIndex--]);
            }
            SetActiveEntry(writeIndex--, pending);
        }
    }

    private void SetActiveEntry(int index, UpdateCallbackEntry entry)
    {
        _updateList[index] = entry;
        _registered[entry.Updateable] = ~index;
    }

    private readonly struct UpdateCallbackEntry : IComparable<UpdateCallbackEntry>
    {
        public readonly IUpdateable Updateable;
        public readonly int Priority;
        public readonly bool SceneScoped;

        public UpdateCallbackEntry(IUpdateable updateable, int priority, bool sceneScoped)
        {
            Updateable = updateable;
            Priority = priority;
            SceneScoped = sceneScoped;
        }

        public int CompareTo(UpdateCallbackEntry other) => other.Priority.CompareTo(Priority);
    }
}
