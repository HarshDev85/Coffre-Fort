// Turns the "wwwroot" folder published by a Lagoon client into a static site, served without the Lagoon server.
// Usage: dotnet run --file PrepareStaticSite.cs -- <wwwroot folder> <base href> <application name>
//
// The Lagoon server normally does these steps at runtime:
//  - serves the files generated in "_vroot" (styles.css, icons.svg, index.html...) at the root of the site
//    (LagoonResourceMiddleware);
//  - replaces the "{BASE_HREF}" and "{APP_NAME}" placeholders of "index.html" (IndexManager);
//  - rewrites "service-worker-assets.js", the list of files cached by the Service Worker
//    (LgServiceWorkerAssetsController + LgApplication.InternalLoadOfflineAssets).

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string VIRTUAL_ROOT = "_vroot/";
const string ASSETS_FILE = "service-worker-assets.js";

// Extensions cached by the Lagoon Service Worker (same list as the Lagoon server)
string[] offlineExtensions = [".blat", ".css", ".dat", ".dll", ".gif", ".html", ".ico", ".jpeg", ".jpg", ".js", ".json", ".png", ".svg", ".ttf", ".wasm", ".woff", ".woff2"];
// Files never cached (same list as the Lagoon server)
string[] excludedFiles =
[
    "service-worker.js",
    "_content/Lagoon.UI/login-callback.html",
    "_content/Microsoft.AspNetCore.Components.WebAssembly.Authentication/AuthenticationService.js",
    "_content/Lagoon.UI.Markdown/js/mermaid.min.js"
];

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: PrepareStaticSite <wwwroot folder> <base href> <application name>");
    return 1;
}
string root = Path.GetFullPath(args[0]);
string baseHref = args[1];
string appName = args[2];

// 1. Copy the "_vroot" files to the root of the site
string vroot = Path.Combine(root, "_vroot");
foreach (string file in Directory.EnumerateFiles(vroot, "*", SearchOption.AllDirectories))
{
    string target = Path.Combine(root, Path.GetRelativePath(vroot, file));
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.Copy(file, target, true);
}

// 2. Replace the placeholders of "index.html"
string indexPath = Path.Combine(root, "index.html");
string index = File.ReadAllText(indexPath)
    .Replace("{BASE_HREF}", baseHref)
    .Replace("{APP_NAME}", appName);
File.WriteAllText(indexPath, index, new UTF8Encoding(false));
// Remove the compressed variants of the template, they don't match the final file any more
foreach (string compressed in new[] { ".br", ".gz" }.Select(ext => indexPath + ext).Where(File.Exists))
{
    File.Delete(compressed);
}
Console.WriteLine($"index.html: base href \"{baseHref}\", name \"{appName}\"");

// 3. Rewrite the list of the files cached by the Service Worker (only when the Service Worker is enabled)
string assetsPath = Path.Combine(root, ASSETS_FILE);
if (!File.Exists(assetsPath))
{
    Console.WriteLine($"{ASSETS_FILE} not found: the Service Worker is disabled.");
    return 0;
}
string js = File.ReadAllText(assetsPath);
int start = js.IndexOf('{');
int end = js.LastIndexOf('}') + 1;
JsonObject manifest = JsonNode.Parse(js[start..end])!.AsObject();
JsonArray assets = manifest["assets"]!.AsArray();
JsonArray kept = [];
foreach (JsonNode? node in assets)
{
    string url = node!["url"]!.GetValue<string>();
    string lower = url.ToLowerInvariant();
    bool isIndex = IsIndex(lower) || (lower.StartsWith(VIRTUAL_ROOT) && IsIndex(lower[VIRTUAL_ROOT.Length..]));
    if (isIndex
        || excludedFiles.Contains(url, StringComparer.OrdinalIgnoreCase)
        || !offlineExtensions.Any(ext => lower.EndsWith(ext, StringComparison.Ordinal)))
    {
        continue;
    }
    if (lower.StartsWith(VIRTUAL_ROOT))
    {
        // The "_vroot" files are served at the root
        node["url"] = url[VIRTUAL_ROOT.Length..];
    }
    kept.Add(node.DeepClone());
}
// The final "index.html", with the hash of its content (checked by the "integrity" of the cache request)
string indexHash = "sha256-" + Convert.ToBase64String(SHA256.HashData(File.ReadAllBytes(indexPath)));
kept.Insert(0, new JsonObject { ["hash"] = indexHash, ["url"] = "index.html" });
manifest["assets"] = kept;
manifest["serverURLs"] = new JsonArray();
File.WriteAllText(assetsPath, js[..start] + manifest.ToJsonString() + js[end..], new UTF8Encoding(false));
foreach (string compressed in new[] { ".br", ".gz" }.Select(ext => assetsPath + ext).Where(File.Exists))
{
    File.Delete(compressed);
}
Console.WriteLine($"{ASSETS_FILE}: {kept.Count} files cached offline (out of {assets.Count}), version {manifest["version"]}");
return 0;

// Is the file an "index*.html" template of the root folder?
static bool IsIndex(string url) => url.StartsWith("index.") && url.EndsWith(".html") && !url.Contains('/');
