using UnityEngine;
using TMPro;
using System.Collections.Generic;

public class Quest : MonoBehaviour
{
    
    // Data
    
    public GameObject Playerobject;
    public PlayerInfo _PlayerInfo;
    
    public TMP_Text MainQuestText;
    public TMP_Text SubQuestText;
    public TMP_Text QuestResultText;

    // 메인 퀘스트 점수
    public int MainQuestScore = 2;
    
    // 서브 퀘스트 점수
    public int SubQuestScore;
    
    // 서브 퀘스트 종류
    public enum SubQuestType
    {
        AttackCard,     // 공격 카드 3회 사용
        HealCard,       // 회복 카드 3회 사용
        NoCardSubmit,   // 밤에 카드 미제출
        Plunder,        // 약탈 2회 성공
        TargetKnockout, // 특정 플레이어 기절
        NoKnockout,     // 기절하지 않고 라운드 종료
        FirstKnockout   // 가장 먼저 기절
    }

    public SubQuestType CurrentSubQuest;

    // 퀘스트 진행 데이터
    private int AttackCount;
    private int HealCount;
    private int PlunderCount;

    private bool IsKnockout;
    private bool IsCardSubmitted;

    private bool IsMainQuestSuccess;
    private bool IsSubQuestSuccess;

    // 특정 플레이어 기절 퀘스트 대상
    private PlayerInfo TargetPlayer;
    
    // Start
    
    void Start()
    {
        _PlayerInfo = Playerobject.GetComponent<PlayerInfo>();

        CommonnessQuest();
    }
    
    // Main Quest

    public void CommonnessQuest()
    {
        // 마피아
        if (_PlayerInfo.PlayerJob == Job.PlayerID.Mafia)
        {
            MainQuestText.text = "시민을 쓰러뜨리세요!";
        }

        // 시민
        else
        {
            MainQuestText.text = "마피아를 잡으세요!";
        }
    }

    // 메인 퀘스트 결과
    public void MainQuestResult(bool isSuccess)
    {
        IsMainQuestSuccess = isSuccess;

        if (isSuccess)
        {
            MainQuestScore = 2;
        }
        else
        {
            MainQuestScore = 0;
        }
    }
    
    // Sub Quest

    // 서브 퀘스트 설정
    public void SetSubQuest(SubQuestType questType, PlayerInfo target = null)
    {
        CurrentSubQuest = questType;
        TargetPlayer = target;

        AttackCount = 0;
        HealCount = 0;
        PlunderCount = 0;

        IsKnockout = false;
        IsCardSubmitted = false;

        IsSubQuestSuccess = false;

        switch (questType)
        {
            case SubQuestType.AttackCard:
                SubQuestText.text = "공격 카드를 3회 이상 사용하세요.";
                SubQuestScore = 2;
                break;

            case SubQuestType.HealCard:
                SubQuestText.text = "회복 카드를 3회 이상 사용하세요.";
                SubQuestScore = 2;
                break;

            case SubQuestType.NoCardSubmit:
                SubQuestText.text = "밤에 카드를 제출하지 마세요.";
                SubQuestScore = 2;
                break;

            case SubQuestType.Plunder:
                SubQuestText.text = "약탈을 2회 성공하세요.";
                SubQuestScore = 3;
                break;

            case SubQuestType.TargetKnockout:
                SubQuestText.text = "특정 플레이어가 기절해야 합니다.";
                SubQuestScore = 3;
                break;

            case SubQuestType.NoKnockout:
                SubQuestText.text = "기절하지 않고 라운드를 종료하세요.";
                SubQuestScore = 3;
                break;

            case SubQuestType.FirstKnockout:
                SubQuestText.text = "가장 먼저 기절하세요.";
                SubQuestScore = 4;
                break;
        }
    }
    
    // Quest Progress

    // 공격 카드 사용
    public void AttackCardUsed()
    {
        if (CurrentSubQuest != SubQuestType.AttackCard)
            return;

        AttackCount++;

        if (AttackCount >= 3)
            IsSubQuestSuccess = true;
    }

    // 회복 카드 사용
    public void HealCardUsed()
    {
        if (CurrentSubQuest != SubQuestType.HealCard)
            return;

        HealCount++;

        if (HealCount >= 3)
            IsSubQuestSuccess = true;
    }

    // 카드 제출
    public void CardSubmitted()
    {
        IsCardSubmitted = true;
    }

    // 약탈 성공
    public void PlunderSuccess()
    {
        if (CurrentSubQuest != SubQuestType.Plunder)
            return;

        PlunderCount++;

        if (PlunderCount >= 2)
            IsSubQuestSuccess = true;
    }
    
    // 플레이어 기절
    public void PlayerKnockout(PlayerInfo player, bool isFirst)
    {
        // 본인이 기절했는가?
        if (player == _PlayerInfo)
        {
            IsKnockout = true;

            // 가장 먼저 기절했는가?
            if (CurrentSubQuest == SubQuestType.FirstKnockout && isFirst)
            {
                IsSubQuestSuccess = true;
            }
        }

        // 특정 플레이어 기절 퀘스트
        if (CurrentSubQuest == SubQuestType.TargetKnockout)
        {
            if (player == TargetPlayer)
            {
                IsSubQuestSuccess = true;
            }
        }
    }

    // Round End

    public void RoundEnd()
    {
        switch (CurrentSubQuest)
        {
            case SubQuestType.NoCardSubmit:
                IsSubQuestSuccess = !IsCardSubmitted;
                break;

            case SubQuestType.NoKnockout:
                IsSubQuestSuccess = !IsKnockout;
                break;
        }

        ShowQuestResult();
    }
    
    // Result
    
    public void ShowQuestResult()
    {
        int totalScore = 0;

        if (IsMainQuestSuccess)
            totalScore += MainQuestScore;

        if (IsSubQuestSuccess)
            totalScore += SubQuestScore;

        QuestResultText.text =
            $"메인 퀘스트: {(IsMainQuestSuccess ? "성공" : "실패")}\n" +
            $"서브 퀘스트: {(IsSubQuestSuccess ? "성공" : "실패")}\n" +
            $"획득 점수: {totalScore}점";
    }
}