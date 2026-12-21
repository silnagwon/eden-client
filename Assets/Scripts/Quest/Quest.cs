using UnityEngine;
public abstract class Quest : MonoBehaviour
{
        // AttackCard,     // 공격 카드 3회 사용
        // HealCard,       // 회복 카드 3회 사용
        // NoCardSubmit,   // 밤에 카드 미제출
        // Plunder,        // 약탈 2회 성공
        // TargetKnockout, // 특정 플레이어 기절
        // NoKnockout,     // 기절하지 않고 라운드 종료
        // FirstKnockout   // 가장 먼저 기절

        public PlayerLegacy.CardData UsedCard;
        public int DownedPlayer;
}
