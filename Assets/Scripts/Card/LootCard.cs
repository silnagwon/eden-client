using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class LootCard : Card
{
    private LootSelectionUI _selectionUI;
    private uint[] _targets;

    public override CardType CardType => CardType.Loot;

    internal void BindSelectionUI(LootSelectionUI selectionUI)
    {
        _selectionUI = selectionUI;
    }

    public void SetTargets(IReadOnlyList<uint> playerIds)
    {
        if (IsSelecting)
            throw new InvalidOperationException("선택 중에는 약탈 대상을 변경할 수 없습니다.");

        ClearPendingSelection();
        if (playerIds == null)
            throw new ArgumentNullException(nameof(playerIds));

        _targets = new uint[playerIds.Count];
        for (int i = 0; i < _targets.Length; i++)
            _targets[i] = playerIds[i];
    }

    protected override void ClearPendingSelection() => _targets = null;

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        var targets = _targets;
        ClearPendingSelection();
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException();
        if (_selectionUI == null)
            throw new InvalidOperationException("약탈 선택 UI가 연결되지 않았습니다.");
        if (targets == null || targets.Length == 0)
            throw new InvalidOperationException("약탈할 플레이어가 없습니다.");

        try
        {
            var selector = _selectionUI.ShowPlayers(this);
            uint playerId = await selector.SelectAsync(targets, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new CardSelectionResult(CardType, CardInstanceId, targetPlayerId: playerId);
        }
        finally
        {
            if (_selectionUI != null)
                _selectionUI.Hide(this);
        }
    }
}
