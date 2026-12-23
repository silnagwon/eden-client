using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>외부 후보를 현재 참가자와 대조하고 선택이 끝날 때까지 유효성을 확인합니다.</summary>
public static class PlayerTargetSelection
{
    public sealed class InvalidatedException : InvalidOperationException
    {
        public InvalidatedException() : base("선택 가능한 대상이 변경되었습니다. 다시 선택하세요.") { }
    }

    internal static bool RequiresTarget(CardType type) => type is CardType.Attack or CardType.Heal or CardType.Loot;

    internal static bool IsEligible(PlayerRegistry players, PlayerInfo user, CardType type, uint id) =>
        players != null && user != null && players.TryGetPlayer(id, out var candidate) && candidate.IsTargetable &&
        (candidate != user || (type != CardType.Attack && type != CardType.Loot));

    public static async Task<CardSelectionResult> SelectAsync(
        Card card, PlayerRegistry players, IReadOnlyList<uint> allowedIds,
        CancellationToken cancellationToken, Func<uint, bool> stillAllowed = null)
    {
        await Awaitable.MainThreadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        if (card == null)
            throw new ArgumentNullException(nameof(card));
        if (allowedIds == null)
            throw new ArgumentNullException(nameof(allowedIds));
        if (players == null || !players.TryGetLocalPlayer(out var user) || !user.isActiveAndEnabled)
            throw new InvalidOperationException("활성 로컬 플레이어를 등록하세요.");

        var type = card.CardType;
        var ids = new List<uint>();
        var candidates = new Dictionary<uint, PlayerInfo>();
        foreach (uint id in allowedIds)
        {
            if (!IsEligible(players, user, type, id) || !players.TryGetPlayer(id, out var player))
                continue;
            if (candidates.TryAdd(id, player))
                ids.Add(id);
        }
        if (ids.Count == 0)
            throw new InvalidOperationException("선택할 수 있는 플레이어가 없습니다.");

        using var selection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bool invalidated = false;

        bool IsCurrent(uint id) =>
            IsEligible(players, user, type, id) && players.TryGetPlayer(id, out var current) &&
            candidates.TryGetValue(id, out var original) && current == original && stillAllowed?.Invoke(id) != false;

        void OnPlayerChanged(uint id)
        {
            if (user == null || !user.IsLocalPlayer || !user.isActiveAndEnabled || (candidates.ContainsKey(id) && !IsCurrent(id)))
            {
                invalidated = true;
                selection.Cancel();
            }
        }

        switch (card)
        {
            case AttackCard attack: attack.SetTargets(ids); break;
            case HealCard heal: heal.SetTargets(ids); break;
            case LootCard loot: loot.SetTargets(ids); break;
            default: throw new ArgumentException("플레이어 대상 선택을 지원하지 않는 카드입니다.", nameof(card));
        }

        players.PlayerChanged += OnPlayerChanged;
        try
        {
            var result = await card.SelectAsync(selection.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (invalidated || result.TargetPlayerId is not uint target || !IsCurrent(target))
                throw new InvalidatedException();
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && invalidated)
        {
            throw new InvalidatedException();
        }
        finally
        {
            players.PlayerChanged -= OnPlayerChanged;
        }
    }
}
