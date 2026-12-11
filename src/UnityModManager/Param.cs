using System;
using System.Collections.Generic;

namespace UnityModManagerNet;

public partial class UnityModManager
{
    /// <summary>UMM's own settings; only the per-mod list mods read (JALib) is kept. The host fills it.</summary>
    public sealed class Param
    {
        [Serializable]
        public class Mod
        {
            public string Id = "";
            public bool Enabled = true;
        }

        public List<Mod> ModParams = new();
    }
}
