using Fantasy;
using Fantasy.Tasks;
using Fantasy.Database;
using MongoDB.Bson;
using MongoDB.Driver;

// ReSharper disable InconsistentNaming

namespace Hotfix;

public sealed class DbMigration_V1 : IDbMigration
{
    /// <summary>
    /// 当前迁移版本号
    /// </summary>
    public int Version => 1;
    
    /// <summary>
    /// 执行迁移逻辑
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="database"></param>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public async FTask Upgrade(Scene scene, IDatabase database)
    {
        // 建索引要转成 MongoDatabase；集合名和实体类型名一致。
        var mongoDatabase = (MongoDatabase)database;
        switch (scene.SceneType)
        {
            case "Operations":
                // Operations 场景绑定 AuthWorld，只迁移账号库。
                // Account.Username 升序唯一索引
                // 用途：注册和登录均通过 Username 字段查询 唯一约束防止重名注册 提升查询效率
                // 字段名用 MongoFilter.Field 取，和实体在库里的名字保持一致。
                await mongoDatabase.CreateIndex<Account>
                (
                    Builders<RawBsonDocument>.IndexKeys.Ascending(MongoFilter.Field<Account>(d => d.Username)),
                    new CreateIndexOptions { Unique = true, Name = "idx_account_name" }
                );
                break;
            case "Address":
                // Address 场景绑定 GameWorld，只迁移玩家库。
                // PlayerData.RoleName 升序唯一索引
                // 用途：创角和登录均通过 RoleName 字段查询 唯一约束防止重名注册 提升查询效率
                await mongoDatabase.CreateIndex<PlayerData>
                (
                    Builders<RawBsonDocument>.IndexKeys.Ascending(MongoFilter.Field<PlayerData>(d => d.RoleName)),
                    new CreateIndexOptions { Unique = true, Name = "idx_player_data_role_name" }
                );
                break;
        }
    }
}