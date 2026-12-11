using UnityEngine;

[CreateAssetMenu(fileName = "Card", menuName = "Card/CardSO")]
public class CardData : ScriptableObject
{
    public enum CardType
    {
        Attack,
        Heal,
        Defence,
        Steal,
        Supply
    }
    
    public enum CardTargetType
    {
        None,
        Self,
        OtherPlayer,
        AnyPlayer
    }
    
    
}
