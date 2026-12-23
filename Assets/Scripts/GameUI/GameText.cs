using System.Collections.Generic;
using Eden.Network.Protocol;

namespace Eden.Game
{
    /// <summary>게임 화면에 쓰는 이름과 설명입니다.</summary>
    internal static class GameText
    {
        public static string Name(PlayerJob job) => job switch
        {
            PlayerJob.MAFIA => "마피아",
            PlayerJob.DOCTOR => "의사",
            PlayerJob.POLICE => "경찰",
            _ => "시민",
        };

        public static string Describe(PlayerJob job) => job switch
        {
            PlayerJob.MAFIA => "밤에 공격하면 한 번에 기절시킵니다.",
            PlayerJob.DOCTOR => "밤에 회복시킨 사람은 그날 밤 기절하지 않습니다.",
            PlayerJob.POLICE => "밤에 카드 1장을 버리고 1명을 조사합니다.",
            _ => "마피아보다 많이 살아남으세요.",
        };

        public static string Name(CardId card) => card switch
        {
            CardId.AttackCard => "공격",
            CardId.DefenseCard => "방어",
            CardId.HealCard => "회복",
            CardId.LootCard => "약탈",
            CardId.DistributionCard => "보급",
            _ => card.ToString(),
        };

        public static string Describe(QuestType quest, string target) => quest switch
        {
            QuestType.UseAttackCard => "공격 카드 3장 사용",
            QuestType.UseHealCard => "회복 카드 3장 사용",
            QuestType.NoNightSubmit => "밤에 카드 내지 않기",
            QuestType.StealSuccess => "약탈 2번 성공",
            QuestType.TargetFaint => $"{target} 기절시키기",
            QuestType.NeverFaint => "한 번도 기절하지 않기",
            QuestType.FirstFaint => "가장 먼저 기절하기",
            _ => string.Empty,
        };

        public static string NicknameOf(this GameState state, uint playerId) => NicknameOf(state.Members, playerId);

        public static string NicknameOf(IReadOnlyList<(uint PlayerId, string Nickname, uint ColorId, uint FaceId, uint HatId, bool IsReady)> members, uint playerId)
        {
            foreach (var member in members)
                if (member.PlayerId == playerId) return member.Nickname;
            return $"플레이어 {playerId}";
        }
    }
}
