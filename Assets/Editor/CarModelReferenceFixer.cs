using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
internal static class CarModelReferenceFixer
{
    private const string ModelPath = "Assets/cars/Range Rover Sports 2018 (.FBX).fbx";
    private const string JeepModelPath = "Assets/cars/Jeep/Jeep_Renegade_2016.fbx";
    private const string PlayerObjectName = "Player Range Rover";

    static CarModelReferenceFixer()
    {
        EditorApplication.delayCall += RepairLoadedSceneReference;
    }

    private static void RepairLoadedSceneReference()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return;
        }

        GameObject modelRoot = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        GameObject jeepModelRoot = AssetDatabase.LoadAssetAtPath<GameObject>(JeepModelPath);
        if (modelRoot == null)
        {
            Debug.LogError("Could not load the Range Rover FBX root GameObject at " + ModelPath);
            return;
        }
        if (jeepModelRoot == null)
        {
            Debug.LogError("Could not load the Jeep FBX root GameObject at " + JeepModelPath);
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene scene = SceneManager.GetSceneAt(sceneIndex);
            if (!scene.isLoaded)
            {
                continue;
            }

            bool sceneChanged = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                sceneChanged |= MarkGeneratedObjectsAsEditorOnly(root.transform);
                sceneChanged |= RepairJeepReference(root, jeepModelRoot, scene);
                Transform playerTransform = FindByName(root.transform, PlayerObjectName);
                if (playerTransform == null)
                {
                    continue;
                }

                PhysicsCarController controller =
                    playerTransform.GetComponent<PhysicsCarController>();
                if (controller == null)
                {
                    continue;
                }

                if (!controller.enabled)
                {
                    controller.enabled = true;
                    EditorUtility.SetDirty(controller);
                    EditorSceneManager.MarkSceneDirty(scene);
                    sceneChanged = true;
                }

                var serializedController = new SerializedObject(controller);
                SerializedProperty modelProperty =
                    serializedController.FindProperty("carModelPrefab");
                if (modelProperty == null || modelProperty.objectReferenceValue == modelRoot)
                {
                    continue;
                }

                modelProperty.objectReferenceValue = modelRoot;
                serializedController.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(controller);
                EditorSceneManager.MarkSceneDirty(scene);
                sceneChanged = true;

                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    modelRoot,
                    out string guid,
                    out long localId);
                Debug.Log(
                    "Repaired Range Rover FBX reference (GUID "
                    + guid + ", local ID " + localId + ").");
            }

            if (sceneChanged && !string.IsNullOrEmpty(scene.path))
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
    }

    private static bool RepairJeepReference(
        GameObject sceneRoot,
        GameObject jeepModelRoot,
        Scene scene)
    {
        if (jeepModelRoot == null)
        {
            return false;
        }

        ProceduralDrivingCity city =
            sceneRoot.GetComponentInChildren<ProceduralDrivingCity>(true);
        if (city == null)
        {
            return false;
        }

        var serializedCity = new SerializedObject(city);
        SerializedProperty jeepProperty = serializedCity.FindProperty("jeepPrefab");
        if (jeepProperty == null || jeepProperty.objectReferenceValue == jeepModelRoot)
        {
            return false;
        }

        jeepProperty.objectReferenceValue = jeepModelRoot;
        serializedCity.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(city);
        EditorSceneManager.MarkSceneDirty(scene);

        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
            jeepModelRoot,
            out string guid,
            out long localId);
        Debug.Log(
            "Assigned Jeep traffic FBX reference (GUID "
            + guid + ", local ID " + localId + ").");
        return true;
    }

    private static bool MarkGeneratedObjectsAsEditorOnly(Transform current)
    {
        bool isGeneratedRoot =
            current.name == "Generated Driving City"
            || current.name == "Generated Realtime Minimap"
            || current.name == "Range Rover Visual Model";
        bool changed = false;

        if (isGeneratedRoot)
        {
            foreach (Transform child in current.GetComponentsInChildren<Transform>(true))
            {
                if ((child.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0)
                {
                    child.gameObject.hideFlags |= HideFlags.DontSaveInEditor;
                    changed = true;
                }
            }
            return changed;
        }

        foreach (Transform child in current)
        {
            changed |= MarkGeneratedObjectsAsEditorOnly(child);
        }
        return changed;
    }

    private static Transform FindByName(Transform current, string objectName)
    {
        if (current.name == objectName)
        {
            return current;
        }

        foreach (Transform child in current)
        {
            Transform found = FindByName(child, objectName);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }
}
