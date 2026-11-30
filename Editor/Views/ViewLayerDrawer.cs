using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UI.Editor
{
    /// <summary>A dropdown of the project's UI layers (Project Settings → Fixer33 → UI Layers) for
    /// <see cref="ViewLayer"/> fields. Stores the layer's id, so renaming a layer keeps the reference.</summary>
    [CustomPropertyDrawer(typeof(ViewLayer))]
    internal sealed class ViewLayerDrawer : PropertyDrawer
    {
        private static readonly List<string> Ids = new();
        private static readonly List<GUIContent> Names = new();

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var idProperty = property.FindPropertyRelative("_id");
            var nameProperty = property.FindPropertyRelative("_name");
            var id = string.IsNullOrEmpty(idProperty.stringValue) ? ViewLayer.DefaultId : idProperty.stringValue;

            Ids.Clear();
            Names.Clear();
            var settings = UILayerSettingsAsset.Find();
            if (settings != null)
            {
                foreach (var layer in settings.Layers)
                {
                    if (layer == null)
                        continue;
                    Ids.Add(layer.Id);
                    Names.Add(new GUIContent(layer.Name));
                }
            }
            else
            {
                Ids.Add(ViewLayer.DefaultId);
                Names.Add(new GUIContent("Default"));
                Ids.Add(ViewLayer.PopupId);
                Names.Add(new GUIContent("Popup"));
            }

            var index = Ids.IndexOf(id);
            if (index < 0)
            {
                index = Ids.Count;
                Ids.Add(id);
                Names.Add(new GUIContent($"(missing) {nameProperty.stringValue}"));
            }

            label = EditorGUI.BeginProperty(position, label, property);
            EditorGUI.BeginChangeCheck();
            var picked = EditorGUI.Popup(position, label, index, Names.ToArray());
            if (EditorGUI.EndChangeCheck() || picked == index && IsMissing(index) == false &&
                nameProperty.stringValue != Names[index].text)
            {
                // Also refreshes the stored name after a rename, so logs show the current one
                idProperty.stringValue = Ids[picked];
                nameProperty.stringValue = Names[picked].text;
            }

            EditorGUI.EndProperty();
        }

        private static bool IsMissing(int index) => Names[index].text.StartsWith("(missing) ");
    }
}
