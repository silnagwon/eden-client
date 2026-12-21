using System;
using UnityEngine;

public class CardScripts : MonoBehaviour
{
    public bool hover = false;
    // public Card CardData;
    public int CardId;
    public string CardName;

    void Start()
    {
        // CardId = CardData.CardId;
        // CardName = CardData.CardName;
    }
    void Update()
    {
        if (hover)
        {
            if (Input.GetMouseButtonDown(0)) {
                // 마우스 왼쪽 버튼을 눌렀을 때 수행할 작업
                Debug.Log("카드 id : " + CardId + ", 카드 이름 : " +  CardName);
            }

        }    
    }
    
    public void OnMouseEnter()
    {
        hover = true;
    }
    public void OnMouseExit()
    {
        hover = false;
    }
}
