using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal static class MossArenaCamera
    {
        private static readonly string[] CoverPaths =
        {
            "Normal World/Moss Vine Cluster/Mask/GameObject",
            "Normal World/Moss Vine Cluster (1)/Mask/GameObject"
        };

        internal static int Prepare(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded ||
                !string.Equals(scene.name, "Tut_03", StringComparison.OrdinalIgnoreCase))
                return 0;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (!string.Equals(root.name, "Black Thread States", StringComparison.Ordinal))
                    continue;

                int count = 0;
                foreach (string path in CoverPaths)
                {
                    var cover = root.transform.Find(path);
                    if (cover == null) continue;
                    var renderer = cover.GetComponent<SpriteRenderer>();
                    if (renderer == null) continue;

                    // Practice starts inside the room, bypassing the approach that reveals it.
                    // Leave vine collisions, fade-group scripts and other scenery intact.
                    renderer.enabled = false;
                    count++;
                }
                return count;
            }
            return 0;
        }
    }
}
