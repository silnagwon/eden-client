namespace Eden.Network.Protocol
{
    public interface IRequest { }
    public interface IServerPacket { }

    public enum PacketTarget : byte { OutGame = 1, InGame = 2 }

    public enum ChatChannel : byte
    {
        All = 1,
        Fainted = 2,
        Mafia = 3,
    }

    public enum QuestType : byte
    {
        None = 0,
        UseAttackCard = 1,
        UseHealCard = 2,
        NoNightSubmit = 3,
        StealSuccess = 4,
        TargetFaint = 5,
        NeverFaint = 6,
        FirstFaint = 7,
    }

    public enum Result : byte
    {
        Ok = 0,

        InvalidNickname,
        NicknameRequired,

        InvalidRoomName,
        InvalidRoomSettings,
        InvalidPassword,
        AlreadyInRoom,
        NotInRoom,
        RoomNotFound,
        WrongPassword,
        RoomFull,
        GameInProgress,
        NotOwner,
        NotEnoughPlayers,
        NotAllReady,
        TargetNotFound,
        CannotKickSelf,
        InvalidState,
    }

    public enum EliminateReason : byte
    {
        Left,
        Disconnected,
    }

    public enum Team : byte
    {
        Mafia = 1,
        Citizen = 2,
    }

    public enum SyncGamePhase : byte // 서버의 GamePhase. Eden.Game.GamePhase와 구분합니다.
    {
        None = 0,
        Morning = 1,
        Night = 2,
    }

    public enum NightEffectType : byte
    {
        Attacked = 0,
        AttackBlocked = 1,
        Healed = 2,
        Looted = 3,
    }

    public enum CardId : short
    {
        AttackCard = 100,
        DefenseCard = 200,
        HealCard = 300,
        LootCard = 400,
        DistributionCard = 500
    }

    public enum PlayerJob : int
    {
        MAFIA,
        DOCTOR,
        POLICE,
        CITIZEN
    }
}
