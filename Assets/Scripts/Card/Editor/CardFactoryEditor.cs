using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CardFactory))]
public sealed class CardFactoryEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        EditorGUILayout.LabelField("프리팹 등록 상태", EditorStyles.boldLabel);
        if (serializedObject.FindProperty("_database").objectReferenceValue == null)
            EditorGUILayout.HelpBox("CardDatabase를 연결하세요.", MessageType.Warning);

        var prefabs = serializedObject.FindProperty("_prefabs");
        var registered = new HashSet<CardType>();
        for (int i = 0; i < prefabs.arraySize; i++)
        {
            var entry = prefabs.GetArrayElementAtIndex(i);
            var type = (CardType)entry.FindPropertyRelative("CardType").uintValue;
            var prefab = entry.FindPropertyRelative("Prefab").objectReferenceValue as GameObject;
            string label = $"Prefabs[{i}] {type}";
            if (!Enum.IsDefined(typeof(CardType), type))
                EditorGUILayout.HelpBox($"{label}은 정의되지 않은 종류입니다.", MessageType.Warning);
            else if (!registered.Add(type))
                EditorGUILayout.HelpBox($"{label} 중복 등록", MessageType.Warning);

            if (prefab == null)
            {
                EditorGUILayout.HelpBox($"{label}에 프리팹이 없습니다.", MessageType.Warning);
                continue;
            }

            EditorGUILayout.LabelField(label, prefab.name);
            var cards = prefab.GetComponents<Card>();
            if (cards.Length != 1)
                EditorGUILayout.HelpBox($"{label} 루트에는 Card가 하나만 있어야 합니다.", MessageType.Warning);
            else if (cards[0].CardType != type)
                EditorGUILayout.HelpBox($"{label}의 실제 종류는 {cards[0].CardType}입니다.", MessageType.Warning);
            if (!prefab.TryGetComponent<CardView>(out _))
                EditorGUILayout.HelpBox($"{label} 루트에 CardView가 없습니다.", MessageType.Warning);
        }

        foreach (CardType type in Enum.GetValues(typeof(CardType)))
        {
            if (!registered.Contains(type))
                EditorGUILayout.HelpBox($"{type} 프리팹이 등록되지 않았습니다.", MessageType.Warning);
        }
    }
}
