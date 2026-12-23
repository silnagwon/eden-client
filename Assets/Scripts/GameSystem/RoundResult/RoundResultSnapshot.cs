using System;
using System.Collections.Generic;
using System.Linq;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Game
{
    public readonly struct PlayerScoreDisplayData
    {
        public uint PlayerId { get; }
        public string Nickname { get; }
        public uint Score { get; }
        public int DisplayOrder { get; }

        internal PlayerScoreDisplayData(uint playerId, string nickname, uint score, int displayOrder)
        {
            PlayerId = playerId;
            Nickname = nickname;
            Score = score;
            DisplayOrder = displayOrder;
        }
    }

    /// <summary>정산 이벤트 시점에 확정한 표시 순서, 이름과 누적 점수입니다.</summary>
    public sealed class RoundResultSnapshot
    {
        public const int MaxPlayers = 12;
        public const uint DefaultMinimumScore = 15;

        public uint Round { get; }
        public Team WinnerTeam { get; }
        public IReadOnlyList<PlayerScoreDisplayData> Players { get; }
        public uint MaximumScore { get; }
        public uint HighestScore { get; }

        private RoundResultSnapshot(RoundResult result, List<PlayerScoreDisplayData> players, uint minimumScore)
        {
            Round = result.Round;
            WinnerTeam = result.WinnerTeam;
            Players = Array.AsReadOnly(players.ToArray());
            HighestScore = players.Max(p => p.Score);
            MaximumScore = Math.Max(1u, Math.Max(minimumScore, HighestScore));
        }

        public static bool TryCreate(GameState state, uint minimumScore, out RoundResultSnapshot snapshot)
        {
            if (!(state?.LastRoundResult is RoundResult result))
            {
                snapshot = null;
                Debug.LogWarning("표시할 라운드 정산 결과가 없습니다.");
                return false;
            }

            return TryCreate(result, state.PlayerIds, state.Members?.Select(m => (m.PlayerId, m.Nickname)),
                minimumScore, out snapshot);
        }

        internal static bool TryCreate(RoundResult result, IReadOnlyList<uint> playerIds,
            IEnumerable<(uint PlayerId, string Nickname)> members, uint minimumScore, out RoundResultSnapshot snapshot)
        {
            snapshot = null;
            int count = result.Scores?.Count ?? 0;
            if (count == 0) return false;
            if (result.Round == 0 || count > MaxPlayers)
            {
                Debug.LogError($"정산을 표시할 수 없습니다. 라운드 {result.Round}, 점수 항목 {count}개 (허용 1~{MaxPlayers}개)");
                return false;
            }

            var scores = new Dictionary<uint, uint>(count);
            foreach (var (id, score) in result.Scores)
            {
                // GameFlowController.ScoresOf와 동일하게 마지막 확정값을 사용합니다.
                if (scores.ContainsKey(id))
                    Debug.LogWarning($"중복 정산 점수 ID {id}. 마지막 점수를 사용합니다.");
                scores[id] = score;
            }

            var names = new Dictionary<uint, string>();
            foreach (var (id, name) in members ?? Array.Empty<(uint, string)>())
            {
                if (!names.TryAdd(id, name))
                {
                    Debug.LogWarning($"중복 멤버 ID {id}. 첫 번째 유효한 이름을 사용합니다.");
                    if (string.IsNullOrWhiteSpace(names[id])) names[id] = name;
                }
            }

            var players = new List<PlayerScoreDisplayData>(scores.Count);
            void Append(uint id)
            {
                if (!names.TryGetValue(id, out var name) || string.IsNullOrWhiteSpace(name))
                    name = $"플레이어 #{id}";
                players.Add(new PlayerScoreDisplayData(id, name, scores[id], players.Count));
            }

            var seen = new HashSet<uint>();
            foreach (uint id in playerIds ?? Array.Empty<uint>())
            {
                if (!seen.Add(id))
                    Debug.LogWarning($"중복 참가자 ID {id}. 첫 번째 위치를 유지합니다.");
                else if (scores.ContainsKey(id))
                    Append(id);
            }

            // 이탈 등으로 참가 순서에서 빠져도 서버가 정산한 행은 보존합니다.
            foreach (uint id in scores.Keys.Where(id => !seen.Contains(id)).OrderBy(id => id))
                Append(id);

            snapshot = new RoundResultSnapshot(result, players, minimumScore);
            return true;
        }
    }
}
