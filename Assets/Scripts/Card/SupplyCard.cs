using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class SupplyCard : Card
{
    public override CardType CardType => CardType.Supply;

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        // 메인 스레드에서 호출하면 프레임을 넘기지 않고 바로 실행됩니다.
        await Awaitable.MainThreadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException("비활성 카드의 선택이 취소되었습니다.");

        // 보급은 추가 선택이 없으므로 두 대상 ID는 기본값인 null을 유지합니다.
        return new CardSelectionResult(CardType, CardInstanceId);
    }
}
