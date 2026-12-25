namespace Eden.Network.Protocol
{
    // 백엔드 core/dto/DtoIds.cs와 동일한 고정 ID입니다.
    public enum RequestIds : ushort
    {
        GetAllRoom = 1001,
        CreateRoom = 1002,
        JoinRoom = 1003,
        ExitRoom = 1004,
        RemoveRoom = 1005,
        CustomizeCharacter = 1006,
        StartGame = 1007,
        SetNickname = 1008,
        Ready = 1009,
        Kick = 1010,
        Heartbeat = 1011,
        ResumeSession = 1012,

        UseCardMorning = 1101,
        GuardAttackMorning = 1102,
        EndTurn = 1103,
        UseCardNight = 1104,
        UseNoCardNight = 1105,
        DiscardCard = 1106,
        UsePoliceActive = 1107,
        Chat = 1108,
        SynchronizeState = 1109,
    }

    public enum ResponseIds : ushort
    {
        GetAllRoom = 2001,
        CreateRoom = 2002,
        JoinRoom = 2003,
        ExitRoom = 2004,
        RemoveRoom = 2005,
        CustomizeCharacter = 2006,
        StartGame = 2007,
        SetNickname = 2008,
        Ready = 2009,
        Kick = 2010,
        Heartbeat = 2011,
        ResumeSession = 2012,

        SynchronizeState = 2101,

        RoomState = 3001,
        Kicked = 3002,
        RoomRemoved = 3003,

        GameStarted = 3101,
        PlayerEliminated = 3102,
        GameEnded = 3103,
        Chat = 3104,
        QuestAssigned = 3105,
        QuestCompleted = 3106,
        RoundResult = 3107,
        JobAssigned = 3108,
        HandUpdated = 3109,
        DiscardRequired = 3110,
        NightStarted = 3111,
        MorningStarted = 3112,
        TurnStarted = 3113,
        AttackGuardGuide = 3114,
        MorningCardUsed = 3115,
        MorningAttackResult = 3116,
        NightResult = 3120,
        PoliceResult = 3121,
        RoundStarted = 3122,
    }
}
