# Eden 클라이언트 TCP 통신

Unity 씬에서 활성 GameObject에 `Eden.Network.NetworkManager`를 붙이고 호출하는 쪽에서 참조를 연결한다. 접속 주소는 `Assets/ScriptableObject/ServerConfig.asset`에만 적고 Inspector의 **Server**에 연결한다. 에디터에서 메뉴 **Tools > Network > 로컬 서버에 접속**을 켜면 같은 포트의 `127.0.0.1`로 접속한다. 이 선택은 각자의 `UserSettings`에 저장되어 커밋되지 않으며 빌드에는 영향이 없다. 다른 주소는 `ConnectAsync(host, port)`로 직접 지정한다. 일반 `ConnectAsync` 연결은 자동 재접속을 하지 않는다. 실제 방과 게임은 아래 복귀 절차를 사용하는 `RoomClient`로 연결한다.

## 닉네임 설정 예시

```csharp
using System;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

public sealed class LobbyExample : MonoBehaviour
{
    [SerializeField] private NetworkManager network;

    private void OnEnable()
    {
        network.Register<SetNicknameResponse>(OnNickname);
        network.Register<RoomStateNotification>(OnRoomState);
    }

    private void OnDisable()
    {
        network.Unregister<SetNicknameResponse>(OnNickname);
        network.Unregister<RoomStateNotification>(OnRoomState);
    }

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

    private void OnNickname(SetNicknameResponse response) =>
        Debug.Log($"닉네임 결과 {response.result}, 플레이어 {response.playerId}");

    private void OnRoomState(RoomStateNotification notification) =>
        Debug.Log($"방 {notification.roomId}");
}
```

- `SendAsync`는 요청을 즉시 MemoryPack으로 직렬화한다. 반환 작업은 해당 프레임을 스트림에 다 쓰면 완료된다. 게임 상태는 서버 응답과 알림에서 갱신한다.
- `Register<T>`와 `Unregister<T>`는 구체적인 수신 DTO 타입을 사용한다. 등록, 해제, 핸들러 실행은 Unity 메인 스레드에서 이뤄진다. 동일 타입에 여러 핸들러를 등록할 수 있으며 같은 핸들러는 한 번만 등록된다. 전달 중 구독 변경은 다음 패킷부터 적용되고 개별 핸들러 예외는 기록 후 다음 핸들러로 넘어간다.
- `Update()`는 수신 순서대로 프레임당 기본 64개까지 전달한다. 타입별 핸들러를 먼저 호출하고 기존 전체 수신 이벤트 `PacketReceived`에도 전달한다. 구독 중에 핸들러가 없는 타입은 건너뛴다.
- 직접 소비하려면 모든 구독을 해제하고 매 프레임 `network.TryDequeue(out var packet)`으로 읽는다. 구독자가 전혀 없으면 직접 폴링용으로 메시지가 쌓이므로 두 방식 중 하나를 사용한다.
- 접속 제한 시간은 10초다. 각 송신도 큐 대기와 소켓 쓰기를 합쳐 10초가 지나면 연결을 종료한다. 방 요청은 큐 대기부터 마지막 응답까지 하나의 제한 시간(기본 10초)을 사용한다.
- 송수신 큐는 각각 256건이다. 송신 큐가 가득 차면 새 요청을 거절한다. 수신 큐가 가득 차면 연결을 종료한다. 패킷을 처리하는 도중 `Disconnect()`를 호출하면 그 패킷의 나머지 구독자 호출도 중단한다.
- `GamePacketHandler`는 수신자가 없는 동안 알림을 256건까지 보관한다. 재등록 시 같은 프레임의 기존 전달 건수까지 합쳐 `_packetsPerFrame` 한도 내에서 처리하고 나머지는 다음 프레임에 처리한다. 원격 종료는 대기 알림 뒤에 전달한다. 257번째 알림이 쌓이면 세션과 알림을 초기화하고 `Disconnected`로 오류를 전달한다.
- 원격 종료 시 자동 전달이 끝나면 `Disconnected`가 발생한다. 정상 종료이면 인자가 null이다. 폴링 방식에서는 종료 이벤트 후에도 다음 연결 성공 전까지 남은 패킷을 읽을 수 있다. `Disconnect()` 및 컴포넌트 비활성화는 접속을 취소하고 세션과 큐를 버린다.
- Inspector에서 **Enable Heartbeat**를 켜면 송신이 5초간 없을 때마다 `HeartbeatRequest`를 보낸다. 일반 요청을 계속 보내도 수신이 없으면 하트비트로 응답을 확인한다. 마지막 정상 패킷 수신 후 20초 동안 응답이 없으면 연결을 종료한다. 메인 스레드가 큐를 비우는 시점은 이 제한 시간에 영향을 주지 않는다. 기본값은 꺼짐이고 ServerNetwork 프리팹에서는 켜져 있다.
- 헤더는 전체 크기(u16 LE), ID(u16 LE), 대상(u8) 순이다. 클라이언트는 송수신 모두 헤더 포함 8192바이트로 제한한다. DTO를 추가할 때는 백엔드와 동일한 필드 순서와 자료형으로 `Protocol`에 정의하고 `DtoIds.cs`와 `Core/PacketRegistry.cs`에 ID, 타입, 대상을 등록한다. 아래 호환성 검사에도 요청 예시를 추가한다.

## 방과 게임 복귀

- 새 서버를 먼저 배포한다. `RoomClient`가 여는 첫 연결은 `ResumeSessionRequest`(1012)에 빈 티켓(null)을 보내고 `ResumeSessionResponse`(2012)로 플레이어 ID와 32바이트 티켓을 받는다. 기존 클라이언트는 티켓 없이 사용할 수 있다.
- 예기치 않은 단절 시 서버는 티켓을 보유한 플레이어의 퇴장을 30초 유예한다. 게임과 턴 타이머는 계속 진행된다. 클라이언트는 입력을 잠그고 각 시도 전 1초, 2초, 4초 기다린다. 한 번의 접속과 동기화 제한 시간은 합쳐서 6초다. 명시적 종료나 비활성화는 재접속을 취소한다.
- 티켓으로 같은 플레이어에 연결한 뒤 방에 속한 경우 `SynchronizeStateRequest`를 보낸다. 방 정보와 게임 상태가 모두 도착해야 입력을 다시 허용한다. 방이 사라졌으면 로비로 돌아간다. 티켓 거절 또는 재시도 소진 시 `Disconnected`가 발생한다.
- 끊긴 방 목록 조회는 일부 결과를 버리고 한 번 더 요청한다. 준비는 복귀 후 같은 대기실에서 본인 상태가 다를 때만 한 번 더 보낸다. 방 생성, 참가, 카드, 턴, 채팅 등은 자동 재전송하지 않는다. 지난 채팅이나 경찰 조사 내역은 서버 스냅샷에 포함되지 않는다.
- 티켓은 메모리에서만 유지되며 프로세스 재시작을 지원하지 않는다. 티켓은 기존 TCP 연결에서 평문으로 오간다. 운영 환경에서는 TLS 등으로 전송 경로를 보호하고 티켓을 기록하지 않는다.

## 로컬 검증

.NET 10 SDK와 같은 상위 폴더에 체크아웃한 `eden-backend`가 필요하다. 클라이언트 저장소 루트에서 실행한다.

```powershell
dotnet run --project Tests/Network/NetworkChecks.csproj
```

백엔드 위치가 다르면 `-p:BackendDir="D:/path/eden-backend/ConsoleApp1/eden-backend"`를 추가한다. DTO 검증에 필요한 서버 코드를 ServerProtocol 테스트 라이브러리로 컴파일하고 별도 서버 프로세스 없이 임시 루프백 포트로 통신한다. 송신 정체와 하트비트 무응답을 실제 제한 시간까지 기다리므로 30초 이상 걸린다.

### Unity Play Mode

Unity CLI와 프로젝트 버전의 Editor, NuGetForUnity로 복원한 MemoryPack이 필요하다. 저장소 루트에서 PowerShell로 실행한다. 스크립트는 `Temp/EdenNetworkPlayMode`에 네트워크 소스와 테스트용 설정을 복사한다. 원본 씬과 패키지 설정은 변경하지 않는다.

```powershell
# 로컬 루프백으로 메인 스레드, 종료, 재접속, 프레임 제한 검증
./Tests/Network/RunPlayMode.ps1

# 별도로 실행한 로컬 테스트 서버에서 닉네임과 방 생성, 응답 및 알림도 검증
./Tests/Network/RunPlayMode.ps1 -ServerPort 7777
```

서버 포트를 생략하면 실제 서버 테스트만 건너뛴다. 결과는 `Temp/EdenNetworkPlayMode/PlayMode.xml`에서 확인한다.
