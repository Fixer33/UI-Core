using UI.ElementSelection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace UI.Editor.ElementSelection
{
    [CustomEditor(typeof(SelectableElement))]
    [CanEditMultipleObjects]
    public class SelectableElementEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = ModuleListEditorHelper.CreateRoot();

            // Draw base properties
            var iterator = serializedObject.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.name == "_modules" || iterator.name == "m_Script")
                    continue;

                if (iterator.name == "_isSelectedByDefault")
                    root.Add(ModuleListEditorHelper.CreateCaption("SETTINGS"));

                var field = new PropertyField(iterator);
                if (iterator.name == "_events")
                    field.AddToClassList("uic-events");
                root.Add(field);
            }

            // Draw modules
            var modulesProp = serializedObject.FindProperty("_modules");
            ModuleListEditorHelper.CreateModuleList(root, modulesProp, typeof(ISelectableElementVisualModule), "Visual Modules");

            return root;
        }
    }
}
