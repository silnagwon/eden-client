using UnityEngine;

public class PlayerJobScripts : MonoBehaviour
{
    public Job.PlayerID PlayerJob;
    private PlayerHandManager _playerHandManager;
    [SerializeField] private PlayerLegacy.CardData _cardData;

    internal void BindHandManager(PlayerHandManager hand)
    {
        _playerHandManager = hand;
    }

    public void AfternoonStart()
    {
        
    }

    public void NightStart()
    {
        if (_playerHandManager == null)
        {
            Debug.LogError($"{name}: PlayerHandManager가 연결되지 않았습니다. PlayerInfo 초기화를 확인하세요.", this);
            return;
        }

        // 마피아행동
        if (PlayerJob == Job.PlayerID.Mafia)
        {
            
        }
        //경찰
        else if (PlayerJob == Job.PlayerID.Police)
        {
            if (_playerHandManager.PlayerHands.Count != 0)
            {
                //함수 플레이어 지목 
            }
        }
        //의사
        else if (PlayerJob == Job.PlayerID.Doctor)
        {
            if (_cardData == null)
            {
                Debug.LogError($"{name}: 의사 행동에 필요한 PlayerLegacy.CardData가 지정되지 않았습니다.", this);
                return;
            }

            if (_cardData.CardId == 0)
            {
                
            }
        }
    }
}
