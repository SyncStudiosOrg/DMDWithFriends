using BepInEx.Logging;

namespace DMDWithFriends
{
    public static class ModLog
    {
        private static ManualLogSource? _source;

        public static void Init(ManualLogSource source) => _source = source;

        public static void Info(object message)
        {
            if (_source != null) _source.LogInfo(message);
            else UnityEngine.Debug.Log(message);
        }

        public static void Log(object message) => Info(message);

        public static void LogWarning(object message)
        {
            if (_source != null) _source.LogWarning(message);
            else UnityEngine.Debug.LogWarning(message);
        }

        public static void LogError(object message)
        {
            if (_source != null) _source.LogError(message);
            else UnityEngine.Debug.LogError(message);
        }
    }
}
