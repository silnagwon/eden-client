using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using UnityEditor;
using UnityEngine;

public static class CardRequestSenderChecks
{
    [MenuItem("Tools/Card/Check Request Sender")]
    private static async void Run()
    {
        try
        {
            await CheckAsync();
            Debug.Log("카드 전송 검사 통과");
        }
        catch (Exception error) { Debug.LogException(error); }
    }

    public static async Task CheckAsync()
    {
        int attempts = 0;
        IRequest observed = null;
        var written = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new CardRequestSender(request =>
        {
            attempts++;
            observed = request;
            return written.Task;
        });

        var discard = new DiscardCardRequest { cardInstanceIds = new uint[] { 0, uint.MaxValue } };
        Require((await sender.SendAsync(null)).Status == CardSendStatus.InvalidRequest && attempts == 0, "빈 요청 차단");
        Require((await sender.SendAsync(discard, new CancellationToken(true))).Status == CardSendStatus.Canceled &&
            attempts == 0, "큐에 넣기 전 취소");
        using var cancel = new CancellationTokenSource();
        var pending = sender.SendAsync(discard, cancel.Token);
        Require(ReferenceEquals(observed, discard) && attempts == 1 && !pending.IsCompleted, "검증된 DTO 전달");
        cancel.Cancel();
        Require(!pending.IsCompleted, "큐에 넣은 프레임의 쓰기 결과 대기");
        written.SetResult(true);
        Require((await pending).Status == CardSendStatus.Sent, "쓰기 완료 이후 취소와 구분");

        var failure = new IOException("write failed");
        sender = new CardRequestSender(_ => Task.FromException(failure));
        var failed = await sender.SendAsync(discard);
        Require(failed.Status == CardSendStatus.Failed && failed.Error == failure, "전송 실패 원인 보존");
        sender = new CardRequestSender(_ => Task.FromCanceled(new CancellationToken(true)));
        Require((await sender.SendAsync(discard)).Status == CardSendStatus.Canceled, "종료로 취소된 송신");
    }

    private static void Require(bool passed, string check)
    {
        if (!passed) throw new InvalidOperationException($"카드 요청 검사 실패 - {check}");
    }
}
