using System;
using System.Collections.Generic;
using Eden.Network.Protocol;
using UnityEngine;

public class PlayerInfo : MonoBehaviour
{
    private PlayerJobScripts _job;
    private PlayerHandManager _hand;
    private HPScripts _hp;
    private uint? _playerId;
    private bool _targetable = true;

    // 기존 손패 조회는 ID가 배정되기 전에도 가능하다. 등록에는 두 조건이 모두 필요하다.
    public bool IsInitialized => _job != null && _hand != null && _hp != null;
    public bool HasPlayerId => _playerId.HasValue;
    public uint PlayerId => _playerId ?? throw new InvalidOperationException("플레이어 ID가 지정되지 않았습니다.");
    internal PlayerRegistry Registry { get; set; }
    public bool IsLocalPlayer => Registry != null && Registry.LocalPlayerId == _playerId;
    public bool IsTargetable => _targetable && !IsFainted && isActiveAndEnabled && IsInitialized;
    public bool IsFainted => _hp != null && _hp.ServerHp == 0;
    public Job.PlayerID PlayerJob => RequireReady(_job).PlayerJob;
    public (string Nickname, uint ColorId, uint FaceId, uint HatId, bool IsReady)? Profile { get; private set; }
    public bool IsMafiaTeammate { get; private set; }
    public (QuestType Type, uint TargetPlayerId)? PersonalQuest { get; private set; }
    public (QuestType Type, uint BonusScore)? CompletedQuest { get; private set; }
    public IReadOnlyList<Card> PlayerHands => RequireReady(_hand).PlayerHands;
    public int PayerHp => RequireReady(_hp).Hp;

    private void Awake()
    {
        if (!TryGetSingle<PlayerInfo>(out _) ||
            !TryGetSingle<PlayerJobScripts>(out var job) ||
            !TryGetSingle<PlayerHandManager>(out var hand) ||
            !TryGetSingle<HPScripts>(out var hp))
        {
            enabled = false;
            return;
        }

        // 모든 참조를 검증한 뒤 같은 손패를 연결한다. 다른 컴포넌트의 Awake 순서에 의존하지 않는다.
        _job = job;
        _hand = hand;
        _hp = hp;
        _job.BindHandManager(_hand);
    }

    public void Initialize(uint playerId)
    {
        if (!IsInitialized)
            throw new InvalidOperationException("플레이어 컴포넌트를 먼저 초기화하세요.");
        if (HasPlayerId)
            throw new InvalidOperationException("이미 플레이어 ID가 지정되었습니다.");

        _playerId = playerId;
    }

    // 한 패킷의 변경 사항을 모두 적용한 뒤에만 기존 PlayerChanged 구독자에게 알린다.
    internal void ApplyGameData((string Nickname, uint ColorId, uint FaceId, uint HatId, bool IsReady)? profile,
        Job.PlayerID job, bool isMafiaTeammate, (QuestType Type, uint TargetPlayerId)? quest,
        (QuestType Type, uint BonusScore)? completed, uint? serverHp = null)
    {
        if (Profile == profile && PlayerJob == job && IsMafiaTeammate == isMafiaTeammate &&
            PersonalQuest == quest && CompletedQuest == completed && _hp.ServerHp == serverHp) return;

        Profile = profile;
        _job.PlayerJob = job;
        IsMafiaTeammate = isMafiaTeammate;
        PersonalQuest = quest;
        CompletedQuest = completed;
        _hp.ApplyServerHp(serverHp);
        NotifyStateChanged();
    }

    // 선택 자격은 외부에서 제공한다. 체력이나 직업 값으로 규칙을 추정하지 않는다.
    public void SetTargetable(bool targetable)
    {
        if (_targetable == targetable)
            return;

        _targetable = targetable;
        NotifyStateChanged();
    }

    public void NotifyStateChanged()
    {
        if (Registry != null)
            Registry.NotifyStateChanged(this);
    }

    private void OnEnable() => NotifyStateChanged();
    private void OnDisable() => NotifyStateChanged();

    private void OnDestroy()
    {
        if (Registry != null)
            Registry.Unregister(PlayerId);
    }

    private bool TryGetSingle<T>(out T component) where T : Component
    {
        var components = GetComponents<T>();
        if (components.Length != 1)
        {
            Debug.LogError($"{name}: {typeof(T).Name} 컴포넌트가 1개 필요합니다. 현재 {components.Length}개입니다.", this);
            component = null;
            return false;
        }

        component = components[0];
        return true;
    }

    private T RequireReady<T>(T component) where T : Component
    {
        if (!IsInitialized)
            throw new InvalidOperationException($"{name}: 플레이어의 필수 컴포넌트가 준비되지 않았습니다.");

        return component;
    }
}
