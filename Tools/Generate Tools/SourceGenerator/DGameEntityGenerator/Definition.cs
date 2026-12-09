namespace DGameEntityGenerator;

public sealed class Definition
{
    public const string TargetNamespace = "GameBattle";
    public const string EntityMetadataName = "GameBattle.Entity";
    public const string ComponentRootMetadataName = "GameBattle.ComponentRoot";
    public const string EntityAttributeMetadataName = "GameBattle.EntityAttribute";
    public const string AwakeSystemMetadataName = "GameBattle.AwakeSystem<T>";
    public const string UpdateSystemMetadataName = "GameBattle.UpdateSystem<T>";
    public const string LateUpdateSystemMetadataName = "GameBattle.LateUpdateSystem<T>";
    public const string FixedUpdateSystemMetadataName = "GameBattle.FixedUpdateSystem<T>";
    public const string DestroySystemMetadataName = "GameBattle.DestroySystem<T>";
    public const string RuntimeInitializeAttributeMetadataName = "UnityEngine.RuntimeInitializeOnLoadMethodAttribute";
}
