using System;
using System.Collections.Generic;
using System.Linq;
using Fantasy;
using Fantasy.Helper;
using GameProto;

namespace Hotfix;

public static class RoomBattleHelper
{
    public static void ClearBattleProgress(this RoomComponent roomComponent)
    {
        roomComponent.IsBattleStarted = false;
        roomComponent.IsBattleEntered = false;

        foreach (var playerInfo in roomComponent.PlayerInfos.Values)
        {
            playerInfo.IsBattleReady = false;
            playerInfo.IsBattleLoaded = false;
        }
    }

    public static void BeginBattleLoading(this RoomComponent roomComponent)
    {
        foreach (var playerInfo in roomComponent.PlayerInfos.Values)
        {
            playerInfo.IsBattleReady = false;
            playerInfo.IsBattleLoaded = false;
        }

        roomComponent.IsBattleStarted = true;
        roomComponent.IsBattleEntered = false;
    }

    public static bool MarkBattleLoaded(this RoomComponent roomComponent, long roleId)
    {
        if (!roomComponent.TryGetPlayer(roleId, out var playerInfo) || playerInfo == null)
        {
            return false;
        }

        playerInfo.IsBattleLoaded = true;
        return true;
    }

    public static bool AreAllPlayersBattleLoaded(this RoomComponent roomComponent)
        => roomComponent.PlayerInfos.Count > 0 && roomComponent.PlayerInfos.Values.All(static player => player.IsBattleLoaded);

    public static void FillBattleLoadingSessions(this G2Game_StartBattleResponse response, RoomComponent roomComponent)
    {
        response.SessionPeerIds = roomComponent.GetOrderedPlayers()
            .Where(static player => player.SessionPeerId != 0)
            .Select(static player => player.SessionPeerId)
            .Distinct()
            .ToList();
    }

    public static bool TryGetBattleChapterConfig(this RoomComponent roomComponent, out ChapterConfig? chapterConfig)
    {
        var playerCount = roomComponent.GetPlayerCount();
        chapterConfig = TbChapterConfig.DataList
            .Where(static config => config is { CanMultiPlayer: true } && config.MapID > 0)
            .OrderBy(static config => config.ChapterID)
            .FirstOrDefault(config => config.MultiPlayerCnt == playerCount);

        chapterConfig ??= TbChapterConfig.DataList
            .Where(static config => config is { CanMultiPlayer: true } && config.MapID > 0)
            .OrderBy(static config => config.ChapterID)
            .FirstOrDefault();

        return chapterConfig != null;
    }

    public static void FillBattleStart(this G2Game_StartBattleResponse response, RoomComponent roomComponent, ChapterConfig chapterConfig)
    {
        var players = roomComponent.GetOrderedPlayers();

        response.RoomId = roomComponent.RoomId;
        response.RoomSeq = roomComponent.RoomSeq;
        response.PlayerCount = players.Count;
        response.RandSeed = BuildBattleRandSeed(roomComponent);
        response.BattleStatus = 0;
        response.IsGuide = 0;
        response.StartTime = unchecked((uint)TimeHelper.Now);
        response.BattleGID = BuildBattleGid(roomComponent);
        response.MultiPlayerBattle = players.Count > 1 ? (byte)1 : (byte)0;
        response.CaptainPlayerId = roomComponent.CaptainRoleId > 0
            ? (ulong)roomComponent.CaptainRoleId
            : players.Count > 0 ? (ulong)players[0].RoleId : 0;
        response.Stage = 1;
        response.MapID = chapterConfig.MapID;
        response.SessionPeerIds = players
            .Where(static player => player.SessionPeerId != 0)
            .Select(static player => player.SessionPeerId)
            .Distinct()
            .ToList();
        response.PlayerDataList.AddRange(players.Select((player, index) => player.ToInnerLevelPlayerData(index + 1)));

        var chapter = InnerChapterInfo.Create();
        chapter.ChapterID = chapterConfig.ChapterID;
        chapter.Difficult = chapterConfig.Difficult;
        response.Chapter = chapter;
    }

    private static int BuildBattleRandSeed(RoomComponent roomComponent)
        => roomComponent.RoomId ^ roomComponent.RoomSeq ^ unchecked((int)TimeHelper.Now);

    private static ulong BuildBattleGid(RoomComponent roomComponent)
        => ((ulong)(uint)roomComponent.RoomId << 32) | (uint)roomComponent.RoomSeq;

    private static InnerLevelPlayerData ToInnerLevelPlayerData(this RoomPlayerInfo playerInfo, int playerId)
    {
        var maxHp = BuildMaxHp(playerInfo);

        var showData = InnerMiniRoleBaseShowData.Create();
        showData.RoleID = (ulong)playerInfo.RoleId;
        showData.WorldID = (uint)Math.Max(playerInfo.ServerId, 0);
        showData.Online = 1;
        showData.FightVal = playerInfo.FightValue;
        showData.RoleName = playerInfo.RoleName;
        showData.Sex = playerInfo.Sex;
        showData.Head = (uint)Math.Max(playerInfo.HeadId, 0);

        var attrData = InnerUnitBattleAttrData.Create();
        attrData.Atk = BuildAtk(playerInfo);
        attrData.Hp = maxHp;
        attrData.MaxHp = maxHp;
        attrData.MoveSpeed = 5;

        var baseData = InnerBattlePlayerBaseData.Create();
        baseData.PlayerLevel = (int)playerInfo.Level;
        baseData.BodyType = (byte)ToRoleBodyType(playerInfo.Sex);
        baseData.AttrData = attrData;

        var runData = InnerLevelUnitRunData.Create();
        runData.Hp = maxHp;
        runData.Level = (int)playerInfo.Level;

        var battleData = InnerBattlePlayerData.Create();
        battleData.RoleID = (ulong)playerInfo.RoleId;
        battleData.PlayerBaseData = baseData;
        battleData.PlayerRunData = runData;

        var playerData = InnerLevelPlayerData.Create();
        playerData.PlayerShowData = showData;
        playerData.PlayerBattleData = battleData;
        return playerData;
    }

    private static int BuildAtk(RoomPlayerInfo playerInfo)
        => Math.Max(10, (int)Math.Max(playerInfo.FightValue / 10u, playerInfo.Level * 5u));

    private static int BuildMaxHp(RoomPlayerInfo playerInfo)
        => Math.Max(100, (int)Math.Max(playerInfo.FightValue, playerInfo.Level * 100u));

    private static RoleBodyType ToRoleBodyType(byte sex)
        => sex == (byte)RoleBodyType.ROLE_BODY_FEMALE ? RoleBodyType.ROLE_BODY_FEMALE : RoleBodyType.ROLE_BODY_MALE;
}
