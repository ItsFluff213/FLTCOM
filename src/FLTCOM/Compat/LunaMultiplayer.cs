using System;
using System.Linq;
using System.Reflection;

namespace FLTCOM.Compat
{
    /// <summary>
    /// Reads Luna Multiplayer's session through reflection, so FLTCOM runs with or without it installed. A session
    /// FLTCOM cannot read counts as connected: the server rules only take features away, so guessing "connected" is safe.
    /// </summary>
    internal static class LunaMultiplayer
    {
        private const int Running = 36;
        private const string ClientAssembly = "LmpClient";
        private const string ListedName = "LMP";

        private static bool _resolved;
        private static PropertyInfo? _networkState;
        private static PropertyInfo? _spectating;
        private static PropertyInfo? _lockQuery;
        private static MethodInfo? _controlLockOwner;
        private static Func<string?>? _playerName;
        private static bool _installed;

        /// <summary>True while connected to a server and in the game.</summary>
        public static bool Connected
        {
            get
            {
                Resolve();
                if (!_installed)
                {
                    return false;
                }
                object? state = Read(() => _networkState?.GetValue(null, null));
                return state == null || Convert.ToInt32(state) >= Running;
            }
        }

        /// <summary>True while the player watches a ship another player flies.</summary>
        public static bool Spectating => Connected && Read(() => _spectating?.GetValue(null, null)) is true;

        /// <summary>The other player flying this vessel, or null when nobody else holds its controls.</summary>
        public static string? OtherPilot(Vessel vessel)
        {
            if (!Connected || _controlLockOwner == null)
            {
                return null;
            }
            string? owner = Read(() => _controlLockOwner.Invoke(_lockQuery!.GetValue(null, null), new object[] { vessel.id })) as string;
            return string.IsNullOrEmpty(owner) || owner == Read(() => _playerName?.Invoke()) as string ? null : owner;
        }

        private static void Resolve()
        {
            if (_resolved)
            {
                return;
            }
            _resolved = true;
            // KSP lists an assembly under its KSPAssembly name, "LMP" for Luna Multiplayer 0.29, not its file name
            // LmpClient.dll, so the client is found by its .NET name, with the listed name as a second chance.
            Assembly? client = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.assembly?.GetName().Name == ClientAssembly || a.name == ListedName)?.assembly;
            if (client == null)
            {
                return;
            }
            _installed = true;
            const BindingFlags Static = BindingFlags.Public | BindingFlags.Static;
            _networkState = client.GetType("LmpClient.MainSystem")?.GetProperty("NetworkState", Static);
            _spectating = client.GetType("LmpClient.VesselUtilities.VesselCommon")?.GetProperty("IsSpectating", Static);
            _lockQuery = client.GetType("LmpClient.Systems.Lock.LockSystem")?.GetProperty("LockQuery", Static);
            _controlLockOwner = _lockQuery?.PropertyType.GetMethod("GetControlLockOwner", new[] { typeof(Guid) });
            PropertyInfo? settings = client.GetType("LmpClient.Systems.SettingsSys.SettingsSystem")?.GetProperty("CurrentSettings", Static);
            _playerName = () =>
            {
                object? current = settings?.GetValue(null, null);
                return current?.GetType().GetProperty("PlayerName")?.GetValue(current, null) as string;
            };
            string missing = string.Join(", ", new[]
            {
                _networkState == null ? "NetworkState" : null,
                _spectating == null ? "IsSpectating" : null,
                _controlLockOwner == null ? "GetControlLockOwner" : null,
                settings == null ? "CurrentSettings" : null,
            }.Where(n => n != null));
            PluginFiles.Log("Luna Multiplayer found" + (missing.Length == 0 ? "" : "; could not read " + missing + ", so FLTCOM treats every session as a server session"));
        }

        private static object? Read(Func<object?> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is TargetInvocationException || e is MemberAccessException || e is InvalidCastException)
            {
                return null;
            }
        }
    }
}
