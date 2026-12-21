using System.Threading;
using System.Threading.Tasks;

/// <summary>실제 전송과 같은 검증을 통과한 요청만 기록합니다. 네트워크 연결은 사용하지 않습니다.</summary>
public sealed class MockCardRequestSender : ICardRequestSender
{
    public enum Mode
    {
        Success,
        Failure,
        Cancel
    }

    private readonly CardRequestSender _sender;

    public Mode SendMode { get; set; }
    public int AttemptCount { get; private set; }
    public CardSelectionResult LastSelection { get; private set; }
    public DefenseCard.Timing? LastDefenseTiming { get; private set; }

    public MockCardRequestSender()
    {
        _sender = new CardRequestSender(RecordAsync);
    }

    public Task<CardSendResult> SendAsync(
        CardSelectionResult selection,
        uint expectedCardInstanceId,
        DefenseCard.Timing? defenseTiming = null,
        CancellationToken cancellationToken = default)
    {
        return _sender.SendAsync(selection, expectedCardInstanceId, defenseTiming, cancellationToken);
    }

    private Task<bool> RecordAsync(
        CardSelectionResult selection, DefenseCard.Timing? defenseTiming, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AttemptCount++;
        LastSelection = selection;
        LastDefenseTiming = defenseTiming;

        if (SendMode == Mode.Cancel)
            return Task.FromCanceled<bool>(new CancellationToken(true));
        return Task.FromResult(SendMode == Mode.Success);
    }
}
