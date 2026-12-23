using System.Collections.Generic;
using System.Linq;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>ServerNetwork에서 현재 게임의 참가자를 관리한다. 씬 이동과 캐릭터 표시는 담당하지 않는다.</summary>
    [DefaultExecutionOrder(-800)]
    [DisallowMultipleComponent, RequireComponent(typeof(GameFlowController), typeof(PlayerRegistry))]
    public sealed class PlayerStateSync : MonoBehaviour
    {
        private const GameChange Relevant = GameChange.GameStarted | GameChange.Participants |
            GameChange.Job | GameChange.Quest | GameChange.GameEnded | GameChange.Session;

        private GameFlowController _flow;
        private PlayerRegistry _registry;
        private readonly HashSet<PlayerInfo> _created = new();

        private void OnEnable()
        {
            _flow = GetComponent<GameFlowController>();
            if (_flow != GameFlowController.Instance) return;
            _registry = GetComponent<PlayerRegistry>();
            _flow.StateChanged += OnStateChanged;
            Apply(_flow.State);
        }

        private void OnDisable()
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            if (_registry != null) ClearPlayers();
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & Relevant) == 0 || !isActiveAndEnabled) return;
            Apply(state);
        }

        private void Apply(GameState state)
        {
            if (!state.IsPlaying)
            {
                ClearPlayers();
                return;
            }

            foreach (uint id in _registry.GetPlayerIds())
                if (!state.PlayerIds.Contains(id)) Remove(id);

            // 로컬 ID가 늦게 도착해도 기존 참가자 오브젝트를 그대로 사용한다.
            if (_registry.LocalPlayerId is uint previous && previous != state.LocalPlayerId)
            {
                if (_registry.TryGetPlayer(previous, out var old))
                {
                    _registry.Unregister(previous);
                    ApplyPlayer(old, state);
                    _registry.TryRegister(old);
                }
            }

            foreach (uint id in state.PlayerIds)
            {
                bool local = id == state.LocalPlayerId;
                if (_registry.TryGetPlayer(id, out var player))
                {
                    if (local && !_registry.LocalPlayerId.HasValue) _registry.TrySetLocal(id);
                    ApplyPlayer(player, state);
                    continue;
                }

                // PlayerInfo.Awake가 의존성을 확인하므로 필수 컴포넌트를 먼저 붙인다.
                var root = new GameObject($"Player {id}");
                root.transform.SetParent(transform, false);
                root.AddComponent<HPScripts>();
                root.AddComponent<PlayerHandManager>();
                root.AddComponent<PlayerJobScripts>();
                player = root.AddComponent<PlayerInfo>();
                player.Initialize(id);
                ApplyPlayer(player, state);
                if (_registry.TryRegister(player, local))
                    _created.Add(player);
                else
                {
                    Destroy(root);
                    Debug.LogError($"참가자 {id} 등록 실패", this);
                }
            }

            PlayerCardAction action = null;
            if (_registry.TryGetLocalPlayer(out var owner) && !owner.TryGetComponent(out action))
                action = owner.gameObject.AddComponent<PlayerCardAction>();
            _flow.BindCardAction(action);
        }

        private static void ApplyPlayer(PlayerInfo player, GameState state)
        {
            uint id = player.PlayerId;
            (string, uint, uint, uint, bool)? profile = null;
            foreach (var member in state.Members)
            {
                if (member.PlayerId != id) continue;
                profile = (member.Nickname, member.ColorId, member.FaceId, member.HatId, member.IsReady);
                break;
            }

            bool local = id == state.LocalPlayerId;
            bool teammate = !local && state.IsLocalParticipant && state.Job == PlayerJob.MAFIA &&
                state.MafiaPlayerIds.Contains(id);
            // 동료 표시는 본인의 비공개 목록에서만 얻는다. 원격 참가자의 직업과 퀘스트는 미공개다.
            player.ApplyGameData(profile, local ? MapJob(state.Job) : Job.PlayerID.Unknown, teammate,
                local ? state.Quest : null, local ? state.CompletedQuest : null);
        }

        private static Job.PlayerID MapJob(PlayerJob? job) => job switch
        {
            PlayerJob.MAFIA => Job.PlayerID.Mafia,
            PlayerJob.DOCTOR => Job.PlayerID.Doctor,
            PlayerJob.POLICE => Job.PlayerID.Police,
            PlayerJob.CITIZEN => Job.PlayerID.Citizen,
            _ => Job.PlayerID.Unknown
        };

        private void ClearPlayers()
        {
            if (_flow != null) _flow.BindCardAction(null);
            foreach (uint id in _registry.GetPlayerIds()) Remove(id);
            _created.Clear();
        }

        private void Remove(uint id)
        {
            _registry.TryGetPlayer(id, out var player);
            _registry.Unregister(id);
            if (player == null) return;
            player.ApplyGameData(null, Job.PlayerID.Unknown, false, null, null);
            // 손패의 부모가 플레이어와 다른 경우에도 선택과 클릭 연결을 즉시 정리한다.
            if (player.TryGetComponent<PlayerHandManager>(out var hand)) hand.ClearHand();
            if (!_created.Remove(player)) return;
            player.gameObject.SetActive(false);
            Destroy(player.gameObject);
        }
    }
}
