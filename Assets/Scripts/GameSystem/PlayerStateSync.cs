using System;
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
            GameChange.Job | GameChange.Quest | GameChange.GameEnded | GameChange.Session | GameChange.Health;

        private GameFlowController _flow;
        private PlayerRegistry _registry;
        private readonly HashSet<PlayerInfo> _created = new();
        private PlayerHandView _handView;
        private PlayerHandManager _sceneHand;
        private IReadOnlyList<(uint CardInstanceId, CardId CardId)> _appliedHand;
        private IReadOnlyList<(uint CardInstanceId, CardId CardId)> _acquisitionBaseline;

        /// <summary>손패 배치와 입력 UI 연결을 마친 신규 카드마다 한 번 호출한다.</summary>
        public event Action<Card> CardAcquired;

        private void OnEnable()
        {
            _flow = GetComponent<GameFlowController>();
            if (_flow != GameFlowController.Instance) return;
            _registry = GetComponent<PlayerRegistry>();
            _flow.StateChanged += OnStateChanged;
            _flow.HandSnapshotChanged += SyncHand;
            Apply(_flow.State);
            foreach (var view in FindObjectsByType<PlayerHandView>(FindObjectsSortMode.None))
            {
                if (!view.isActiveAndEnabled || view.Factory == null) continue;
                AttachHandView(view);
                break;
            }
        }

        private void OnDisable()
        {
            if (_flow != null)
            {
                _flow.StateChanged -= OnStateChanged;
                _flow.HandSnapshotChanged -= SyncHand;
            }
            if (_registry != null) ClearPlayers();
            _handView = null;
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
            if (_registry.TryGetLocalPlayer(out var owner))
            {
                if (!owner.TryGetComponent(out action))
                    action = owner.gameObject.AddComponent<PlayerCardAction>();
                if (!action.IsConfigured)
                    action.Initialize(_registry, owner.GetComponent<PlayerHandManager>());
                if (_handView != null && (_sceneHand == null || _sceneHand.gameObject != owner.gameObject))
                    SyncHand(state);
            }
            else if (_sceneHand != null) ClearSceneHand();
            _flow.BindCardAction(action);
        }

        internal bool HasCurrentHand(GameState state) => _handView == null ||
            (_sceneHand != null && ReferenceEquals(_appliedHand, state.Hand));

        internal void AttachHandView(PlayerHandView view)
        {
            if (!isActiveAndEnabled || _registry == null || view.Factory == null || _handView == view) return;
            ClearSceneHand();
            _handView = view;
            SyncHand(_flow.State);
            _flow.RefreshCardWindow();
        }

        internal void DetachHandView(PlayerHandView view)
        {
            if (!ReferenceEquals(_handView, view)) return;
            ClearSceneHand();
            _handView = null;
            _flow.RefreshCardWindow();
        }

        private void SyncHand(GameState state, bool restored = false)
        {
            if (_handView == null) return;
            if (!state.IsLocalParticipant || !_registry.TryGetLocalPlayer(out var local) || local.PlayerId != state.LocalPlayerId)
            {
                ClearSceneHand();
                return;
            }
            if (restored || !state.HasHandSnapshot) _acquisitionBaseline = null;
            if (state.IsHandSnapshotRejected)
            {
                _handView.SetCardInputEnabled(false);
                return;
            }

            IReadOnlyList<Card> created;
            try
            {
                var hand = local.GetComponent<PlayerHandManager>();
                if (_sceneHand != hand)
                {
                    ClearSceneHand();
                    hand.Initialize(_handView.Factory, _handView.HandRoot);
                    _sceneHand = hand;
                }

                if (_sceneHand.ApplySnapshot(state.Hand, out created))
                    _handView.PlayerHandInfoInput(_sceneHand.PlayerHands);
                _appliedHand = state.Hand;
                _handView.SetCardInputEnabled(true);
            }
            catch (Exception error)
            {
                _appliedHand = null;
                _handView.SetCardInputEnabled(false);
                Debug.LogWarning($"손패 카드를 동기화할 수 없습니다. {error.Message}", this);
                return;
            }

            // 생성 실패 시에는 직전 성공 상태를 보존하고, UI만 재생성한 기존 ID는 제외한다.
            var previous = _acquisitionBaseline;
            _acquisitionBaseline = state.HasHandSnapshot ? state.Hand : null;
            if (previous == null || CardAcquired == null) return;
            for (int i = 0; i < created.Count; i++)
            {
                var card = created[i];
                if (previous.Any(entry => entry.CardInstanceId == card.CardInstanceId)) continue;
                try { CardAcquired?.Invoke(card); }
                catch (Exception error) { Debug.LogException(error, this); }
            }
        }

        private void ClearSceneHand()
        {
            if (_sceneHand != null) _sceneHand.ReleaseSceneBinding();
            _sceneHand = null;
            _appliedHand = null;
            _acquisitionBaseline = null;
            if (_handView == null) return;
            _handView.SetCardInputEnabled(false);
            _handView.PlayerHandInfoInput(null);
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
                local ? state.Quest : null, local ? state.CompletedQuest : null,
                state.TryGetHp(id, out uint hp) ? hp : (uint?)null);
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
            ClearSceneHand();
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
