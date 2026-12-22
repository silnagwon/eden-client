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
        // 조준경 버튼은 목록 대신 해당 플레이어의 캐릭터 위에 표시합니다.
        if (button.TryGetComponent<TargetMarker>(out var marker))
        {
            marker.Follow(id);
            return;
        }

        var label = button.GetComponentInChildren<Text>(true);
        if (label == null || label.font == null)
            throw new InvalidOperationException("플레이어 버튼에는 폰트가 지정된 Text가 필요합니다.");

        label.text = $"플레이어  {id}";
    }
}
