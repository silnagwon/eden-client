using UnityEngine;
using System.Collections.Generic;

public class PlayerInfo : MonoBehaviour
{   
    PlayerJobScripts playerJobScripts;
    public Job.PlayerID PlayerJob;
    PlayerHandManager playerHandManager;
    public List<Eden.Player.CardData> PlayerHands;
    HPScripts playerHPScripts;
    public int PayerHp;
    
    void Start()
    {
        playerJobScripts = gameObject.AddComponent<PlayerJobScripts>();
        PlayerJob = playerJobScripts.PlayerJob; 
        playerHandManager = gameObject.AddComponent<PlayerHandManager>();
        PlayerHands = playerHandManager.PlayerHands;
        playerHPScripts = gameObject.AddComponent<HPScripts>();
        PayerHp = playerHPScripts.Hp;
    }
}
