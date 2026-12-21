# Eden 클라이언트 TCP 통신

Unity 씬에서 활성 GameObject에 `Eden.Network.NetworkManager`를 붙이고 호출하는 쪽에서 참조를 연결한다. 기본 접속 주소는 `127.0.0.1:7777`이며 Inspector 또는 `ConnectAsync(host, port)`에서 변경할 수 있다. 자동 접속과 재접속은 하지 않는다.

## 닉네임 설정 예시

```csharp
using System;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

public sealed class LobbyExample : MonoBehaviour
{
    [SerializeField] private NetworkManager network;

    private void OnEnable() => network.PacketReceived += Receive;
    private void OnDisable() => network.PacketReceived -= Receive;

    public async void Join(string nickname)
    {
        try
        {
            if (!network.IsConnected)
                await network.ConnectAsync(destroyCancellationToken);
            await network.SendAsync(new SetNicknameRequest { nickname = nickname });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Debug.LogException(error); }
    }

    private void Receive(IServerPacket packet)
    {
        if (packet is SetNicknameResponse response)
            Debug.Log($"닉네임 결과 {response.result}, 플레이어 {response.playerId}");
    }
}
```

- `SendAsync`는 요청을 즉시 MemoryPack으로 직렬화한다. 반환 작업은 해당 프레임을 스트림에 다 쓰면 완료된다. 게임 상태는 서버 응답과 알림에서 갱신한다.
- `PacketReceived`를 구독하면 Unity 메인 스레드에서 프레임당 기본 64개까지 전달된다. 직접 소비하려면 구독 없이 `Update`에서 `network.TryDequeue(out var packet)`을 사용한다. 두 방식은 동일한 큐를 소비한다.
- 연결 제한 시간은 10초다. 송수신 큐는 각각 256건이다. 송신 큐가 가득 차면 새 요청을 거절한다. 수신 큐가 가득 차면 연결을 종료한다.
- 원격 종료 시 남은 수신 패킷을 모두 소비하면 `Disconnected`가 발생한다. 정상 종료이면 인자가 null이다. `Disconnect()` 및 컴포넌트 비활성화는 접속을 취소하고 세션과 큐를 버린다.
- 헤더는 전체 크기(u16 LE), ID(u16 LE), 대상(u8) 순이다. 클라이언트는 송수신 모두 헤더 포함 8192바이트로 제한한다. 서버 DTO 변경 시 `Protocol`의 필드 순서와 자료형 및 `Core/PacketCodec.cs`의 ID와 대상을 함께 확인한다.

## 로컬 검증

.NET 10 SDK와 같은 상위 폴더에 체크아웃한 `eden-backend`가 필요하다. 클라이언트 저장소 루트에서 실행한다.

```powershell
dotnet run --project Tests/Network/NetworkChecks.csproj
```

백엔드 위치가 다르면 `-p:BackendDir="D:/path/eden-backend/ConsoleApp1/eden-backend"`를 추가한다. 테스트는 서버 DTO와 패킷 코드를 읽어 클라이언트 테스트에 포함하며, 별도 서버 프로세스 없이 임시 루프백 포트로 통신한다.
