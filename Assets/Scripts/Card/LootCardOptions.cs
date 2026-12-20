using System;
using System.Collections.Generic;
using System.Threading;

/// <summary>외부에서 공개한 선택 후보의 복사본입니다. 내용이 바뀌면 제공자가 Invalidated를 취소합니다.</summary>
public sealed class LootCardOptions
{
    public uint PlayerId { get; }
    public IReadOnlyList<uint> CardIds { get; }
    public CancellationToken Invalidated { get; }

    public LootCardOptions(uint playerId, IReadOnlyList<uint> cardIds, CancellationToken invalidated = default)
    {
        if (cardIds == null)
            throw new ArgumentNullException(nameof(cardIds));

        var ids = new uint[cardIds.Count];
        var seen = new HashSet<uint>();
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = cardIds[i];
            if (!seen.Add(ids[i]))
                throw new InvalidOperationException("약탈 대상 카드의 선택 식별값이 중복되었습니다.");
        }

        PlayerId = playerId;
        CardIds = Array.AsReadOnly(ids);
        Invalidated = invalidated;
    }
}
