using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace EchoDemo.Editor
{
    public static partial class EchoArchitectureGuard
    {
        // Shared with pixelpipe.texture_style. Approval is an explicit art decision.
        static void ValidateGroundTiles(List<string> violations, List<string> checks)
        {
            const string root = "Assets/Resources/EchoGround";
            const string manifest = "ProjectSettings/EchoGroundApproved.sha256";
            if (!File.Exists(manifest) || !Directory.Exists(root))
            {
                violations.Add("Missing EchoGround or its approval manifest. See Handbook §787.");
                return;
            }

            var remaining = new HashSet<string>(File.ReadAllLines(manifest), StringComparer.Ordinal);
            remaining.Remove("");
            if (remaining.Count == 0) violations.Add("EchoGround approval list is empty.");
            int count = 0;
            using var sha = SHA256.Create();
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("_n.png", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.EndsWith("_d.png", StringComparison.Ordinal))
                {
                    violations.Add($"Unexpected EchoGround file {name}. Use *_d.png or *_n.png.");
                    continue;
                }
                using var stream = File.OpenRead(path);
                var hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!remaining.Remove(hash + "  " + name))
                    violations.Add($"Unapproved EchoGround tile {name}. Check pixel style and visual approval (§787).");
                else count++;
            }
            foreach (var entry in remaining)
                violations.Add($"Missing or changed EchoGround baseline: {entry}");
            checks.Add($"GroundApproved={count}");
        }
    }
}
