using Eden.Network.Protocol;

/// <summary>서버 카드 ID를 클라이언트 표시 및 선택에 쓰는 카드 종류로 변환합니다.</summary>
public static class CardIdMapping
{
    /// <summary>클라이언트에서 지원하지 않는 서버 카드 ID는 null을 반환합니다.</summary>
    public static CardType? ToCardType(CardId cardId) => cardId switch
    {
        CardId.AttackCard => CardType.Attack,
        CardId.DefenseCard => CardType.Defense,
        CardId.HealCard => CardType.Heal,
        CardId.LootCard => CardType.Loot,
        CardId.DistributionCard => CardType.Supply,
        _ => null,
    };
}
