using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>모든 후보에 동일한 뒷면을 사용합니다. ID는 클릭 결과로만 전달합니다.</summary>
[DisallowMultipleComponent]
public sealed class TargetCardSelector : SelectionButtonList
{
    public Task<uint> SelectAsync(IReadOnlyList<uint> cardIds, CancellationToken cancellationToken)
        => SelectButtonAsync(cardIds, cancellationToken);
}
