using Unity.Scripting.LifecycleManagement;
using UnityEngine;

using Object = UnityEngine.Object;

namespace GroveGames.DependencyInjection.Unity
{
    [NoAutoStaticsCleanup]
    internal static class GameObjectStaging
    {
        private static Transform? s_transform;

        public static Transform GetTransform()
        {
            if (s_transform != null)
            {
                return s_transform;
            }

            var gameObject = new GameObject(nameof(GameObjectStaging))
            {
                hideFlags = HideFlags.HideAndDontSave
            };

            gameObject.SetActive(false);

            if (Application.isPlaying)
            {
                Object.DontDestroyOnLoad(gameObject);
            }

            s_transform = gameObject.transform;
            return s_transform;
        }
    }
}
