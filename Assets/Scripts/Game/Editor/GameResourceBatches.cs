using UnityEditor;

// 项目层向通用工具提供玩法清单，独立复制工具时无需引用 Game 程序集。
internal static class GameResourceBatches
{
    [InitializeOnLoadMethod]
    private static void Register()
    {
        foreach (var batch in GameConfig.ResourceBatches)
            ResGroupValidator.RegisterBatch(batch.Name, batch.RequiredKeys, batch.OptionalKeys);
    }
}
