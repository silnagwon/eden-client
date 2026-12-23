#if UNITY_EDITOR
using System;
using Eden.Network.Protocol;
using UnityEditor;
using UnityEngine;

namespace Eden.Game
{
    // 런타임의 GameState와 이벤트를 건드리지 않고 정산 입력만 만들어 확인합니다.
    [CustomEditor(typeof(RoundResultView))]
    internal sealed class RoundResultViewEditor : Editor
    {
        private int _count = 6;
        private bool _zeroScores;
        private bool _missingName;
        private bool _tie;
        private bool _includeZero;
        private bool _largeScore;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var view = (RoundResultView)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("결산 미리보기", EditorStyles.boldLabel);
            var controller = view.GetComponent<RoundResultController>();
            if (!Application.IsPlaying(view.gameObject) || !view.isActiveAndEnabled || GameFlowController.Instance)
            {
                EditorGUILayout.HelpBox("GameScene을 서버 없이 Play Mode에서 실행하세요.", MessageType.Info);
                return;
            }

            if (!controller || !controller.isActiveAndEnabled)
            {
                EditorGUILayout.HelpBox("같은 Canvas의 RoundResultController를 활성화하세요.", MessageType.Warning);
                return;
            }

            _count = EditorGUILayout.IntSlider("인원", _count, 1, RoundResultSnapshot.MaxPlayers);
            _zeroScores = EditorGUILayout.Toggle("전원 0점", _zeroScores);
            using (new EditorGUI.DisabledScope(_zeroScores))
            {
                _includeZero = EditorGUILayout.Toggle("0점 포함", _includeZero);
                _tie = EditorGUILayout.Toggle("최고점 동점", _tie);
                _largeScore = EditorGUILayout.Toggle("uint 최대 점수", _largeScore);
            }
            _missingName = EditorGUILayout.Toggle("마지막 닉네임 누락", _missingName);
            EditorGUILayout.LabelField("현재 연출 상태", controller.State.ToString());
            if (GUILayout.Button("정적 결산 표시")) ShowPreview(controller, false);
            if (GUILayout.Button("전체 결산 연출 재생 / 재시작")) ShowPreview(controller, true);
            using (new EditorGUI.DisabledScope(controller.State != PresentationState.Showing &&
                                               controller.State != PresentationState.Animating))
            {
                if (GUILayout.Button("점수 즉시 완료")) controller.CompleteImmediately();
            }
            if (GUILayout.Button("연출 취소 / 초기화")) controller.CancelPresentation();
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        private void ShowPreview(RoundResultController controller, bool animate)
        {
            int count = _count;
            string[] names = { "달빛여우", "노을", "푸른별", "자작나무", "유자차", "여름비",
                "산들바람", "아침이슬", "모닥불", "단풍", "새벽안개", "초승달" };
            uint[] points = { 12, 7, 18, 6, 11, 4, 9, 5, 8, 13, 7, 10 };
            if (_includeZero) points[count > 2 ? 1 : 0] = 0;
            if (_largeScore || _tie) points[0] = _largeScore ? uint.MaxValue : 18u;
            if (_tie) points[count - 1] = points[0];
            var ids = new uint[count];
            var members = new (uint, string)[count];
            var scores = new (uint, uint)[count];
            for (int i = 0; i < count; i++)
            {
                ids[i] = (uint)(100 + i);
                members[i] = (ids[i], _missingName && i == count - 1 ? null : names[i]);
                scores[count - 1 - i] = (ids[i], _zeroScores ? 0u : points[i]);
            }

            var result = new RoundResult(2, Team.Citizen, Array.Empty<(uint, QuestType, uint)>(), scores);
            if (!RoundResultSnapshot.TryCreate(result, ids, members, controller.MinimumBarScore, out var snapshot))
                return;

            if (animate) controller.BeginResult(snapshot);
            else controller.ShowStaticPreview(snapshot);
        }
    }
}
#endif
