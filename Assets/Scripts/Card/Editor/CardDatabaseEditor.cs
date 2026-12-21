using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CardDatabase))]
public sealed class CardDatabaseEditor : Editor
{
    private IReadOnlyList<string> _issues;
    private int _validatedVersion;

    private void OnEnable() => Undo.undoRedoPerformed += Invalidate;

    private void OnDisable() => Undo.undoRedoPerformed -= Invalidate;

    private void Invalidate()
    {
        _issues = null;
        Repaint();
    }

    public override void OnInspectorGUI()
    {
        bool edited = DrawDefaultInspector();
        int version = EditorUtility.GetDirtyCount(target);
        if (edited || _issues == null || version != _validatedVersion)
        {
            _issues = ((CardDatabase)target).ValidateData();
            _validatedVersion = version;
        }

        if (_issues.Count == 0)
            EditorGUILayout.HelpBox("모든 카드 데이터가 등록되었습니다.", MessageType.Info);
        else
            EditorGUILayout.HelpBox(string.Join("\n", _issues), MessageType.Warning);

        // 중복된 항목도 수정할 수 있도록 조회 결과 대신 실제 등록 행별로 표시합니다.
        var cards = serializedObject.FindProperty("_cards");
        for (int i = 0; i < cards.arraySize; i++)
        {
            var entry = cards.GetArrayElementAtIndex(i);
            var sprite = entry.FindPropertyRelative("_cardImage").objectReferenceValue as Sprite;
            if (sprite == null)
                continue;

            var type = (CardType)entry.FindPropertyRelative("_cardType").uintValue;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                DrawSprite(this, sprite, 56);
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField($"Cards[{i}]  {type}", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(sprite.name);
                }
            }
        }
    }

    internal static void DrawSprite(Editor owner, Sprite sprite, float size)
    {
        var rect = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
        var preview = AssetPreview.GetAssetPreview(sprite);
        if (preview == null)
        {
            if (AssetPreview.IsLoadingAssetPreview(sprite.GetEntityId()))
                owner.Repaint();
            preview = AssetPreview.GetMiniThumbnail(sprite);
        }

        if (preview != null)
            GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit);
    }
}
