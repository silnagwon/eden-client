using System;

namespace Eden.Game
{
    /// <summary>결산 전체가 공유하는 시계입니다. 호출자가 프레임당 한 번만 시간을 전달합니다.</summary>
    public sealed class RoundResultAnimator
    {
        public const float DefaultDuration = 1.5f;

        private double _elapsed;
        private double _duration;

        public double Progress { get; private set; }
        public bool IsRunning { get; private set; }
        public bool IsCompleted { get; private set; }

        public void Begin(float duration = DefaultDuration)
        {
            _elapsed = 0;
            _duration = duration > 0 && !float.IsInfinity(duration) ? duration : 0;
            Progress = 0;
            IsCompleted = false;
            IsRunning = true;
            if (_duration == 0) Complete();
        }

        public double Tick(float deltaTime) => Tick(deltaTime, out _);

        // 마지막 프레임에서 점수 증가에 쓰지 않은 시간은 결과 유지에 넘깁니다.
        internal double Tick(double deltaTime, out double unusedTime)
        {
            unusedTime = IsCompleted ? deltaTime : 0;
            if (!IsRunning || !(deltaTime > 0)) return Progress;

            _elapsed += deltaTime;
            if (_elapsed >= _duration)
            {
                unusedTime = _elapsed - _duration;
                Complete();
            }
            else
                Progress = EvaluateEaseOut(_elapsed / _duration);

            return Progress;
        }

        public static double EvaluateEaseOut(double t)
        {
            if (!(t > 0)) return 0;
            if (t >= 1) return 1;

            double remaining = 1 - t;
            // 끝에 가까워져 세제곱이 반올림되더라도 완료 전에는 1 미만을 유지합니다.
            return Math.Min(1 - remaining * remaining * remaining, 0.9999999999999999);
        }

        public void Complete()
        {
            if (!IsRunning) return;
            _elapsed = _duration;
            Progress = 1;
            IsRunning = false;
            IsCompleted = true;
        }

        public void Cancel()
        {
            _elapsed = 0;
            Progress = 0;
            IsRunning = false;
            IsCompleted = false;
        }
    }
}
