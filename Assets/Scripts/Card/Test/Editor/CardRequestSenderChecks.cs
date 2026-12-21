using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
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
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public static async Task CheckAsync()
    {
        var mock = new MockCardRequestSender();
        ICardRequestSender sender = mock;
        var morning = DefenseCard.Timing.MorningReaction;
        var night = DefenseCard.Timing.NightSubmission;
        var supply = new CardSelectionResult(CardType.Supply, 0);
        var defense = new CardSelectionResult(CardType.Defense, 0);

        async Task CheckSelection(CardSelectionResult selection, DefenseCard.Timing? timing = null)
        {
            int before = mock.AttemptCount;
            var result = await sender.SendAsync(selection, selection.CardInstanceId, timing);
            Require(result.Status == CardSendStatus.Sent && mock.AttemptCount == before + 1 &&
                    mock.LastSelection == selection && mock.LastDefenseTiming == timing,
                $"{selection.CardType} 선택 전달");
        }

        await CheckSelection(new CardSelectionResult(CardType.Attack, uint.MaxValue, 0));
        await CheckSelection(new CardSelectionResult(CardType.Heal, 0, uint.MaxValue));
        await CheckSelection(supply);
        await CheckSelection(defense, morning);
        await CheckSelection(defense, night);
        await CheckSelection(new CardSelectionResult(CardType.Loot, 0, uint.MaxValue, 0));

        async Task Reject(CardSelectionResult selection, DefenseCard.Timing? timing = null)
        {
            var result = await sender.SendAsync(selection, 0, timing);
            Require(result.Status == CardSendStatus.InvalidRequest, $"{selection?.CardType} 잘못된 입력 차단");
        }

        int attempts = mock.AttemptCount;
        await Reject(null);
        await Reject(new CardSelectionResult((CardType)uint.MaxValue, 0));
        await Reject(new CardSelectionResult(CardType.Supply, 1));
        await Reject(new CardSelectionResult(CardType.Supply, 0, 1));
        await Reject(supply, night);
        await Reject(defense);
        await Reject(defense, (DefenseCard.Timing)99);
        await Reject(new CardSelectionResult(CardType.Defense, 0, null, 2), morning);
        await Reject(new CardSelectionResult(CardType.Attack, 0));
        await Reject(new CardSelectionResult(CardType.Heal, 0, 1, 2));
        await Reject(new CardSelectionResult(CardType.Loot, 0, 1));
        await Reject(new CardSelectionResult(CardType.Loot, 0, null, 2));
        var canceled = await sender.SendAsync(supply, 0, cancellationToken: new CancellationToken(true));
        Require(canceled.Status == CardSendStatus.Canceled && mock.AttemptCount == attempts, "사전 차단");

        mock.SendMode = MockCardRequestSender.Mode.Failure;
        Require((await sender.SendAsync(supply, 0)).Status == CardSendStatus.Failed, "Mock 실패");
        mock.SendMode = MockCardRequestSender.Mode.Cancel;
        Require((await sender.SendAsync(supply, 0)).Status == CardSendStatus.Canceled, "Mock 취소");
        Require(mock.AttemptCount == attempts + 2, "Mock 시도 횟수");

        sender = new CardRequestSender();
        Require((await sender.SendAsync(supply, 0)).Status == CardSendStatus.NotConfigured, "미연결");
        var error = new InvalidOperationException();
        sender = new CardRequestSender((_, _, _) => Task.FromException<bool>(error));
        var failed = await sender.SendAsync(supply, 0);
        Require(failed.Status == CardSendStatus.Failed && failed.Error == error, "전송 예외 보존");

        using var source = new CancellationTokenSource();
        sender = new CardRequestSender(async (_, _, token) =>
        {
            await Task.Delay(1000, token);
            return true;
        });
        var pending = sender.SendAsync(supply, 0, cancellationToken: source.Token);
        Require(!pending.IsCompleted, "비동기 전송 대기");
        source.Cancel();
        Require((await pending).Status == CardSendStatus.Canceled, "전송 중 토큰 취소");

        CheckMemoryPackValues();
        await CheckSendFailuresAsync(supply);
        await CheckOverlappingSendsAsync();
    }

    // 라이브러리와 클라이언트 자료형만 확인한다. 서버 패킷 구조나 null 표현을 가정하지 않는다.
    private static void CheckMemoryPackValues()
    {
        foreach (uint id in new[] { 0u, 0x80000000u, uint.MaxValue })
        {
            byte[] bytes = MemoryPackSerializer.Serialize(id);
            Require(MemoryPackSerializer.Deserialize<uint>(bytes) == id, "MemoryPack uint 왕복");
        }

        foreach (uint? id in new uint?[] { null, 0, uint.MaxValue })
        {
            byte[] bytes = MemoryPackSerializer.Serialize(id);
            Require(MemoryPackSerializer.Deserialize<uint?>(bytes) == id, "MemoryPack uint? 왕복");
        }
    }

    private static async Task CheckSendFailuresAsync(CardSelectionResult selection)
    {
        // 실제 소켓이나 임시 패킷 없이 전송 함수에서 발생할 수 있는 예외를 주입한다.
        foreach (Exception error in new Exception[]
        {
            new ObjectDisposedException("connection"),
            new MemoryPackSerializationException("serialization failed"),
            new OverflowException()
        })
        {
            int calls = 0;
            var sender = new CardRequestSender((_, _, _) =>
            {
                calls++;
                throw error;
            });
            var result = await sender.SendAsync(selection, selection.CardInstanceId);
            Require(result.Status == CardSendStatus.Failed && result.Error == error && calls == 1,
                $"{error.GetType().Name} 보존 및 재시도 방지");
        }
    }

    private static async Task CheckOverlappingSendsAsync()
    {
        var attack = new CardSelectionResult(CardType.Attack, uint.MaxValue, 0);
        var defense = new CardSelectionResult(CardType.Defense, 0);
        var timing = DefenseCard.Timing.NightSubmission;
        var write = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = new CancellationTokenSource();
        int calls = 0;
        var sender = new CardRequestSender((selection, context, token) =>
        {
            calls++;
            if (selection == attack && context == null && token == source.Token)
                return write.Task;
            return Task.FromResult(selection == defense && context == timing && !token.CanBeCanceled);
        });

        var first = sender.SendAsync(attack, attack.CardInstanceId, cancellationToken: source.Token);
        Require(!first.IsCompleted, "첫 요청의 비동기 대기");
        var second = sender.SendAsync(defense, defense.CardInstanceId, timing);
        var disconnect = new IOException("connection closed during write");
        write.SetException(disconnect);
        var results = await Task.WhenAll(first, second);
        Require(results[0].Status == CardSendStatus.Failed && results[0].Error == disconnect &&
                results[1].Status == CardSendStatus.Sent && calls == 2, "동시 요청의 결과 분리와 재시도 방지");

        // 전송 함수가 이미 쓰기를 마친 뒤 호출자의 토큰이 취소되는 경우를 재현한다.
        sender = new CardRequestSender((_, _, _) =>
        {
            source.Cancel();
            return Task.FromResult(true);
        });
        var sent = await sender.SendAsync(attack, attack.CardInstanceId, cancellationToken: source.Token);
        Require(sent.Status == CardSendStatus.Sent, "늦은 취소로 전송 성공을 덮어쓰지 않음");
    }

    private static void Require(bool passed, string check)
    {
        if (!passed)
            throw new InvalidOperationException($"카드 전송 검사 실패 - {check}");
    }
}
