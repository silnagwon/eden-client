using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class HealCard : Card
{
    private HealSelectionUI _selectionUI;
    private List<uint> _targets;

    public override CardType CardType => CardType.Heal;

    internal void BindSelectionUI(HealSelectionUI selectionUI)
    {
        _selectionUI = selectionUI;
    }

    /// <summary>회복은 다른 플레이어 한 명을 대상으로 합니다. 후보에서 카드 사용자를 제외해 복사합니다.</summary>
    public void SetTargets(IReadOnlyList<uint> playerIds, uint userPlayerId)
    {
        if (IsSelecting)
            throw new InvalidOperationException("선택 중에는 대상을 변경할 수 없습니다.");

        _targets = null;
        if (playerIds == null)
            throw new ArgumentNullException(nameof(playerIds));

        var targets = new List<uint>(playerIds.Count);
        foreach (uint id in playerIds)
        {
            if (id != userPlayerId)
                targets.Add(id);
        }
        _targets = targets;
    }

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        var targets = _targets;
        _targets = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException("비활성 카드의 선택이 취소되었습니다.");
        if (_selectionUI == null)
            throw new InvalidOperationException("씬의 회복 선택 UI가 연결되지 않았습니다.");
        if (targets == null || targets.Count == 0)
            throw new InvalidOperationException("회복할 다른 플레이어가 없습니다. 선택 전에 SetTargets를 호출하세요.");

        try
        {
            PlayerSelector selector = _selectionUI.Show(this);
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
