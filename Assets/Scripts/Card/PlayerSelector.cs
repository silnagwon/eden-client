using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class PlayerSelector : SelectionButtonList
{
    public Task<uint> SelectAsync(IReadOnlyList<uint> playerIds, CancellationToken cancellationToken)
        => SelectButtonAsync(playerIds, cancellationToken);

    protected override void ConfigureButton(Button button, uint id)
    {
        var label = button.GetComponentInChildren<Text>(true);
        if (label == null || label.font == null)
            throw new InvalidOperationException("플레이어 버튼에는 폰트가 지정된 Text가 필요합니다.");

        label.text = $"플레이어  {id}";
    }
}
