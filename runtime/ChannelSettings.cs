using System;
using System.IO;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    // channel.json is local to this Windows user. Only setup-channel.ps1 creates a pairing.
    sealed class ChannelSettings
    {
        public int schema { get; set; }
        public string threadId { get; set; }
        public string displayName { get; set; }
        public string oneDriveRoot { get; set; }

        public string SharedDirectory {
            get { return Path.Combine(oneDriveRoot, "Qibai", "channels", threadId); }
        }

        public static ChannelSettings Load(string profile)
        {
            string path = Path.Combine(profile, "channel.json");
            try {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete)) {
                    if (file.Length == 0 || file.Length > 8192) return null;
                    using (var reader = new StreamReader(file, new UTF8Encoding(false, true))) {
                        var json = new JavaScriptSerializer { MaxJsonLength = 8192, RecursionLimit = 4 };
                        var config = json.Deserialize<ChannelSettings>(reader.ReadToEnd());
                        Guid id;
                        if (config == null || config.schema != 1 ||
                            !Guid.TryParseExact(config.threadId, "D", out id) || id == Guid.Empty) return null;
                        string root = config.oneDriveRoot;
                        if (String.IsNullOrWhiteSpace(root) || root.Length < 3 || !Char.IsLetter(root[0]) ||
                            root[1] != ':' || (root[2] != '\\' && root[2] != '/')) return null;
                        config.oneDriveRoot = Path.GetFullPath(root);
                        config.threadId = id.ToString("D");
                        config.displayName = String.IsNullOrWhiteSpace(config.displayName) ? "Codex" : config.displayName.Trim();
                        if (config.displayName.Length > 64 || Array.Exists(config.displayName.ToCharArray(), Char.IsControl))
                            return null;
                        return config;
                    }
                }
            } catch (IOException) { }
              catch (UnauthorizedAccessException) { }
              catch (SecurityException) { }
              catch (ArgumentException) { }
              catch (InvalidOperationException) { }
              catch (FormatException) { }
              catch (OverflowException) { }
              catch (NotSupportedException) { }
            return null;
        }
    }
}
