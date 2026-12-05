using System.Collections.Generic;
using Fantasy;
using Fantasy.Network;

namespace Hotfix;

public static class BattleGateNotifyHelper
{
    public static void BroadcastBattleLoading(this Scene scene, List<UInt128> sessionPeerIds)
    {
        if (sessionPeerIds == null || sessionPeerIds.Count == 0)
        {
            return;
        }

        foreach (var sessionPeerId in sessionPeerIds)
        {
            if (scene.TryGetEntity<Session>(sessionPeerId, out var targetSession))
            {
                targetSession.Send(S2C_NotifyBattleLoading.Create());
            }
        }
    }

    public static void BroadcastEnterBattle(this Scene scene, G2Game_StartBattleResponse response)
    {
        if (response == null || response.SessionPeerIds == null || response.SessionPeerIds.Count == 0)
        {
            return;
        }

        foreach (var sessionPeerId in response.SessionPeerIds)
        {
            if (scene.TryGetEntity<Session>(sessionPeerId, out var targetSession))
            {
                targetSession.Send(response.ToEnterBattleNotify());
            }
        }
    }

    private static S2C_NotifyEnterBattle ToEnterBattleNotify(this G2Game_StartBattleResponse response)
    {
        var notify = S2C_NotifyEnterBattle.Create();
        notify.RandSeed = response.RandSeed;
        notify.PlayerCount = response.PlayerCount;
        notify.IsHaveRoomInfo = response.RoomId > 0 ? (byte)1 : (byte)0;
        if (response.RoomId > 0)
        {
            var roomInfo = CSRoomInfo.Create();
            roomInfo.RoomId = response.RoomId;
            roomInfo.RoomSeq = response.RoomSeq;
            roomInfo.CaptainRoleId = response.CaptainPlayerId;
            notify.RoomInfoList = roomInfo;
        }

        notify.BattleStatus = response.BattleStatus;
        notify.IsGuide = response.IsGuide;
        notify.StartTime = response.StartTime;
        notify.BattleGID = response.BattleGID;
        notify.MultiPlayerBattle = response.MultiPlayerBattle;
        notify.CaptainPlayerId = response.CaptainPlayerId;
        ToCSPlayerDataList(response.PlayerDataList, notify.PlayerDataList);
        if (response.Chapter != null)
        {
            var chapter = CSChapterInfo.Create();
            chapter.ChapterID = response.Chapter.ChapterID;
            chapter.Difficult = response.Chapter.Difficult;
            notify.Chapter = chapter;
        }

        notify.Stage = response.Stage;
        notify.MapID = response.MapID;
        return notify;
    }

    /// <summary>
    /// 把内网协议里的玩家战斗数据转成客户端协议的数据。
    /// </summary>
    private static void ToCSPlayerDataList(List<InnerLevelPlayerData> source, List<CSLevelPlayerData> result)
    {
        if (source == null)
        {
            return;
        }

        foreach (var playerData in source)
        {
            if (playerData == null)
            {
                continue;
            }

            var target = CSLevelPlayerData.Create();
            if (playerData.PlayerShowData != null)
            {
                var show = playerData.PlayerShowData;
                var showData = CSMiniRoleBaseShowData.Create();
                showData.Uin = show.Uin;
                showData.RoleID = show.RoleID;
                showData.WorldID = show.WorldID;
                showData.Online = show.Online;
                showData.FightVal = show.FightVal;
                showData.VIPLevel = show.VIPLevel;
                showData.RoleName = show.RoleName;
                showData.Sex = show.Sex;
                showData.Head = show.Head;
                showData.HeadSex = show.HeadSex;
                showData.HeadURL = show.HeadURL;
                showData.HeadFrame = show.HeadFrame;
                target.PlayerShowData = showData;
            }

            if (playerData.PlayerBattleData != null)
            {
                var battle = playerData.PlayerBattleData;
                var battleData = CSBattlePlayerData.Create();
                battleData.RoleID = battle.RoleID;
                if (battle.PlayerBaseData != null)
                {
                    var baseData = battle.PlayerBaseData;
                    var targetBaseData = CSBattlePlayerBaseData.Create();
                    targetBaseData.PlayerLevel = baseData.PlayerLevel;
                    targetBaseData.BodyType = baseData.BodyType;
                    targetBaseData.FashionID = baseData.FashionID;
                    targetBaseData.WeaponFashionID = baseData.WeaponFashionID;
                    targetBaseData.CreateRoleDays = baseData.CreateRoleDays;
                    targetBaseData.FailureCount = baseData.FailureCount;
                    if (baseData.AttrData != null)
                    {
                        var attrData = baseData.AttrData;
                        var targetAttrData = CSUnitBattleAttrData.Create();
                        targetAttrData.Atk = attrData.Atk;
                        targetAttrData.Hp = attrData.Hp;
                        targetAttrData.MaxHp = attrData.MaxHp;
                        targetAttrData.MoveSpeed = attrData.MoveSpeed;
                        targetBaseData.AttrData = targetAttrData;
                    }

                    battleData.PlayerBaseData = targetBaseData;
                }

                if (battle.PlayerRunData != null)
                {
                    var runData = battle.PlayerRunData;
                    var targetRunData = CSLevelUnitRunData.Create();
                    targetRunData.Hp = runData.Hp;
                    targetRunData.Level = runData.Level;
                    targetRunData.Exp = runData.Exp;
                    targetRunData.Gold = runData.Gold;
                    battleData.PlayerRunData = targetRunData;
                }

                target.PlayerBattleData = battleData;
            }

            result.Add(target);
        }
    }
}
