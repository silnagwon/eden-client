// 클라이언트에서만 사용하는 구분값입니다. 서버 카드 ID로 직접 변환하지 않습니다.
public enum CardType : uint
{
    Attack,
    Heal,
    Defense,
    Loot,
    Supply
}
