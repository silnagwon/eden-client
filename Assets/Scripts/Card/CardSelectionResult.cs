/// <summary>정상적으로 완료된 카드 선택입니다. 선택하지 않은 대상은 null로 표현합니다.</summary>
public sealed class CardSelectionResult
{
    public CardType CardType { get; }
    public uint CardInstanceId { get; }
    public uint? TargetPlayerId { get; }
    public uint? TargetCardInstanceId { get; }

    public CardSelectionResult(
        CardType cardType,
        uint cardInstanceId,
        uint? targetPlayerId = null,
        uint? targetCardInstanceId = null)
    {
        CardType = cardType;
        CardInstanceId = cardInstanceId;
        TargetPlayerId = targetPlayerId;
        TargetCardInstanceId = targetCardInstanceId;
    }
}
