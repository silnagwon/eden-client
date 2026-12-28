using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Eden.Exhibition
{
    // 이 인스턴스가 시작한 자식 프로세스만 관리한다.
    internal sealed class BotProcessLauncher : IDisposable
    {
        private Process _process;
        private volatile uint[] _botIds = Array.Empty<uint>();
        internal uint[] BotIds => _botIds;
        internal int? ProcessId => _process?.Id;

        internal static string ExecutablePath
        {
            get
            {
#if UNITY_EDITOR
                return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Bots", "EdenBots.exe"));
#else
                return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Bots", "EdenBots.exe"));
#endif
            }
        }

        internal void Start(ExhibitionConfig config, string host, int port, uint roomId, int target, string password)
        {
            if (_process != null) throw new InvalidOperationException("이미 봇을 실행했습니다.");
            if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer)
                throw new PlatformNotSupportedException("전시용 봇은 Windows x64에서만 실행할 수 있습니다.");
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown || port < 1 || port > 65535)
                throw new ArgumentException("접속 중인 서버 주소를 확인하세요.");

            string path = ExecutablePath;
            if (!File.Exists(path)) throw new FileNotFoundException($"전시용 봇 실행 파일을 찾지 못했습니다. {path}");
            string mode = config.BotMode.ToString().ToLowerInvariant();
            var start = new ProcessStartInfo
            {
                FileName = path,
                WorkingDirectory = Path.GetDirectoryName(path),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = FormattableString.Invariant($"--host {host} --port {port} --room-id {roomId} --target {target} --mode {mode} --delay-ms {config.BotActionDelayMs} --auto")
            };
            // 비밀번호는 명령줄, 로그, Unity의 전역 환경에 남기지 않는다.
            const string key = "EDEN_ROOM_PASSWORD";
            if (string.IsNullOrEmpty(password)) start.EnvironmentVariables.Remove(key);
            else start.EnvironmentVariables[key] = password;
            int index = 1;
            foreach (string nickname in config.BotNicknames())
                start.EnvironmentVariables[$"EDEN_BOT_NAME_{index++}"] = nickname;
            using (var unity = Process.GetCurrentProcess())
                start.EnvironmentVariables["EDEN_UNITY_PID"] = unity.Id.ToString(CultureInfo.InvariantCulture);
            try
            {
                _process = Process.Start(start) ?? throw new InvalidOperationException("봇 프로세스를 실행할 수 없습니다.");
                _process.OutputDataReceived += OnOutput;
                _process.BeginOutputReadLine();
            }
            finally { start.EnvironmentVariables.Remove(key); }
        }

        // 출력 스레드는 불변 스냅샷만 교체한다. Unity API는 메인 스레드에서 사용한다.
        private void OnOutput(object sender, DataReceivedEventArgs args)
        {
            const string prefix = "EDEN_BOTS ";
            if (args.Data == null || !args.Data.StartsWith(prefix, StringComparison.Ordinal)) return;
            string[] values = args.Data.Substring(prefix.Length).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length > 11) return;
            var ids = new uint[values.Length];
            for (int i = 0; i < values.Length; i++)
                if (!uint.TryParse(values[i], out ids[i])) return;
            _botIds = ids;
        }

        internal bool TryGetExitCode(out int code)
        {
            code = 0;
            if (_process == null || !_process.HasExited) return false;
            code = _process.ExitCode;
            return true;
        }

        public void Dispose()
        {
            var process = _process;
            if (process == null) return;
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
                // Kill은 비동기다. 다음 방에서 이전 프로세스와 겹치지 않게 종료를 확인한다.
                if (!process.WaitForExit(500))
                    throw new TimeoutException("이전 봇 프로세스가 아직 종료되지 않았습니다.");
            }
            process.Dispose();
            _process = null;
        }
    }
}
