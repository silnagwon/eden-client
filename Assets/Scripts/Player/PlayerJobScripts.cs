using UnityEngine;

public class PlayerJobScripts : MonoBehaviour
{
    public Job.PlayerID PlayerJob;
    private PlayerHandManager _playerHandManager;
    private Eden.Player.CardData _cardData;

    private void Awake()
    {
        _playerHandManager = gameObject.GetComponent<PlayerHandManager>();
    }
    public void AfternoonStart()
    {
        
    }

    public void NightStart()
    {
        
        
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
            if (_cardData.CardId == 0)
            {
                
            }
        }
    }
}
