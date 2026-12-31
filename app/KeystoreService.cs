// Keystore checks, password changes and alias renames, done through Java's keytool.
// Checks and password changes mirror verify-keystore.ps1 and change-keystore-password.ps1.
// Note: built with the compiler included in Windows, which supports C# 5 only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SigningKeyTool
{
    /// <summary>A problem whose message is meant to be shown to the user.</summary>
    public class KeystoreException : Exception
    {
        public KeystoreException(string message) : base(message) { }
    }

    public enum KeyPasswordState { SameAsKeystore, OwnPasswordValid, OwnPasswordWrong, OwnPasswordMissing }

    public class KeyEntry
    {
        public string Alias, Type, Expiry, Sha1, Sha256;
        public string CertificateChain;     // SHA-256 of every certificate, used to prove nothing was lost
        public KeyPasswordState PasswordState;
        public string Password;             // the password that unlocks this key, when known

        public bool IsPrivateKey { get { return Type == "PrivateKeyEntry"; } }
        public bool IsUnlocked { get { return Password != null; } }
    }

    public class KeystoreService
    {
        private const int KeytoolTimeoutMs = 60000;
        private readonly string keytool;

        public KeystoreService()
        {
            keytool = FindKeytool();
            if (keytool == null)
                throw new KeystoreException("Java's keytool was not found. Install a JDK or Android Studio, or set JAVA_HOME.");
        }

        /// <summary>Whether Java's keytool can be found on this PC.</summary>
        public static bool IsAvailable { get { return FindKeytool() != null; } }

        public static string TempPathFor(string path) { return AddSuffix(path, "_temp"); }
        public static string UpdatedPathFor(string path) { return AddSuffix(path, "_updated"); }

        /// <summary>Returns what is wrong with the new password, or null if it is fine.</summary>
        public static string CheckNewPassword(string newPassword, string repeated, string oldPassword)
        {
            if (newPassword.Length < 6) return "The new password must be at least 6 characters.";
            if (newPassword.Any(c => c < ' ' || c > '~'))
                return "Use only English letters, digits and symbols in the new password; other characters can break Android builds.";
            if (newPassword == oldPassword) return "The new password is the same as the current one.";
            if (newPassword != repeated) return "The two new passwords do not match.";
            return null;
        }

        /// <summary>Returns what is wrong with the new alias, or null if it is fine.</summary>
        public static string CheckNewAlias(string newAlias)
        {
            return Regex.IsMatch(newAlias, @"\A[A-Za-z0-9]([A-Za-z0-9 ._-]*[A-Za-z0-9._-])?\z") ? null
                : "The new alias can only use English letters, digits, spaces, dots, dashes and underscores, and must start with a letter or digit.";
        }

        /// <summary>
        /// Checks the keystore password and returns the private keys inside. Throws if the password is
        /// wrong. keyPassword may be empty; it is only used for keys that have their own password.
        /// </summary>
        public List<KeyEntry> Verify(string path, string storePassword, string keyPassword)
        {
            return OpenAndUnlock(path, storePassword, keyPassword).Where(e => e.IsPrivateKey).ToList();
        }

        /// <summary>
        /// Applies the changes to a "_temp" copy of the keystore, verifies the copy, then renames it to
        /// "_updated". The original is only read. Returns the updated file's path.
        /// newPassword (null = keep) is set on the keystore and on every key in it. newAlias (null = keep)
        /// is given to the key named alias, which may be null when the keystore has only one key.
        /// </summary>
        public string SaveChanges(string path, string storePassword, string keyPassword,
            string newPassword, string alias, string newAlias, bool replaceExisting)
        {
            string temp = TempPathFor(path);
            string updated = UpdatedPathFor(path);
            if (!replaceExisting && File.Exists(updated)) throw new KeystoreException("This file already exists: " + updated);

            File.Copy(path, temp, replaceExisting);
            try
            {
                File.SetAttributes(temp, FileAttributes.Normal);
                if (HashOf(temp) != HashOf(path)) throw new KeystoreException("The temp copy does not match the original file.");

                List<KeyEntry> entries = OpenAndUnlock(temp, storePassword, keyPassword);
                bool isPkcs12 = IsPkcs12(temp);
                RequireChangeable(entries, isPkcs12);
                if (newAlias != null) RenameKey(temp, entries, alias, newAlias, storePassword);
                if (newPassword != null) SetPasswords(temp, entries, isPkcs12, storePassword, newPassword);
                RequireChanged(temp, entries, storePassword, newPassword);

                if (File.Exists(updated) && replaceExisting) File.Replace(temp, updated, null);
                else File.Move(temp, updated);
                return updated;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private List<KeyEntry> OpenAndUnlock(string path, string storePassword, string keyPassword)
        {
            KeytoolResult list = List(path, storePassword);
            if (!list.Ok)
            {
                if (list.Output.Contains("password was incorrect")) throw new KeystoreException("The keystore password is wrong.");
                throw new KeystoreException("Could not read this file as a keystore, so the password was not checked.\r\n" + list.Error);
            }

            List<KeyEntry> entries = ParseEntries(list.Output);
            foreach (KeyEntry key in entries.Where(e => e.IsPrivateKey))
            {
                if (Unlocks(path, key.Alias, storePassword, storePassword))
                {
                    key.PasswordState = KeyPasswordState.SameAsKeystore;
                    key.Password = storePassword;
                }
                else if (string.IsNullOrEmpty(keyPassword))
                {
                    key.PasswordState = KeyPasswordState.OwnPasswordMissing;
                }
                else if (Unlocks(path, key.Alias, storePassword, keyPassword))
                {
                    key.PasswordState = KeyPasswordState.OwnPasswordValid;
                    key.Password = keyPassword;
                }
                else
                {
                    key.PasswordState = KeyPasswordState.OwnPasswordWrong;
                }
            }
            return entries;
        }

        private static void RequireChangeable(List<KeyEntry> entries, bool isPkcs12)
        {
            if (!entries.Any(e => e.IsPrivateKey))
                throw new KeystoreException("This keystore has no private key, so it is not an app signing key.");
            if (entries.Any(e => !e.IsPrivateKey && e.Type != "trustedCertEntry"))
                throw new KeystoreException("This keystore holds other kinds of secrets that this app cannot safely change.");

            foreach (KeyEntry key in entries.Where(e => e.IsPrivateKey))
            {
                if (isPkcs12 && key.PasswordState != KeyPasswordState.SameAsKeystore)
                    throw new KeystoreException("Key '" + key.Alias + "' has a separate password inside a PKCS12 file, which keytool cannot change.");
                if (key.PasswordState == KeyPasswordState.OwnPasswordMissing)
                    throw new KeystoreException("Key '" + key.Alias + "' has its own password. Enter it in the \"Key password\" box.");
                if (key.PasswordState == KeyPasswordState.OwnPasswordWrong)
                    throw new KeystoreException("The key password for '" + key.Alias + "' is wrong.");
            }
        }

        // Also updates the entry in the list, so later steps and the final check expect the new alias.
        private void RenameKey(string path, List<KeyEntry> entries, string alias, string newAlias, string storePassword)
        {
            List<KeyEntry> matches = entries.Where(e => e.IsPrivateKey && (alias == null || e.Alias == alias)).ToList();
            if (matches.Count > 1) throw new KeystoreException("This file has several keys. Click Verify, then choose which one to rename.");
            if (matches.Count == 0) throw new KeystoreException("The key '" + alias + "' was not found in this file.");
            KeyEntry key = matches[0];

            newAlias = newAlias.ToLowerInvariant();     // Java keystores store aliases in lowercase
            if (key.Alias == newAlias) throw new KeystoreException("The new alias is the same as the current one (upper and lower case do not matter).");
            if (entries.Any(e => e.Alias == newAlias)) throw new KeystoreException("This file already has an entry named '" + newAlias + "'.");

            KeytoolResult result = Run(
                new[] { "-changealias", "-alias", key.Alias, "-destalias", newAlias, "-keystore", path,
                        "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY" },
                new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_KEY", key.Password } });
            if (!result.Ok) throw new KeystoreException("Renaming key '" + key.Alias + "' failed: " + result.Error);
            key.Alias = newAlias;
        }

        private void SetPasswords(string path, List<KeyEntry> entries, bool isPkcs12, string oldPassword, string newPassword)
        {
            KeytoolResult result = Run(
                new[] { "-storepasswd", "-keystore", path, "-storepass:env", "KS_STORE", "-new:env", "KS_NEW" },
                new Dictionary<string, string> { { "KS_STORE", oldPassword }, { "KS_NEW", newPassword } });
            if (!result.Ok) throw new KeystoreException("Changing the keystore password failed: " + result.Error);

            // PKCS12 keys follow the keystore password; JKS keys must be changed one by one.
            if (isPkcs12) return;
            foreach (KeyEntry key in entries.Where(e => e.IsPrivateKey && e.Password != newPassword))
            {
                result = Run(
                    new[] { "-keypasswd", "-alias", key.Alias, "-keystore", path,
                            "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY", "-new:env", "KS_NEW" },
                    new Dictionary<string, string> { { "KS_STORE", newPassword }, { "KS_KEY", key.Password }, { "KS_NEW", newPassword } });
                if (!result.Ok) throw new KeystoreException("Changing the password of key '" + key.Alias + "' failed: " + result.Error);
            }
        }

        private void RequireChanged(string path, List<KeyEntry> expectedEntries, string oldPassword, string newPassword)
        {
            string storePassword = newPassword ?? oldPassword;
            KeytoolResult list = List(path, storePassword);
            if (!list.Ok) throw new KeystoreException("The password does not open the changed copy: " + list.Error);
            if (newPassword != null && List(path, oldPassword).Ok) throw new KeystoreException("The old password still opens the changed copy.");
            if (Describe(ParseEntries(list.Output)) != Describe(expectedEntries))
                throw new KeystoreException("The changed copy does not contain the expected keys.");

            foreach (KeyEntry key in expectedEntries.Where(e => e.IsPrivateKey))
                if (!Unlocks(path, key.Alias, storePassword, newPassword ?? key.Password))
                    throw new KeystoreException("The password does not unlock key '" + key.Alias + "' in the changed copy.");
        }

        private static string Describe(IEnumerable<KeyEntry> entries)
        {
            return string.Join("\n", entries.Select(e => e.Alias + "|" + e.Type + "|" + e.CertificateChain)
                .OrderBy(s => s, StringComparer.Ordinal));
        }

        private KeytoolResult List(string path, string storePassword)
        {
            return Run(new[] { "-list", "-v", "-keystore", path, "-storepass:env", "KS_STORE" },
                new Dictionary<string, string> { { "KS_STORE", storePassword } });
        }

        // Creating a signing request (output discarded) forces keytool to unlock the private key.
        private bool Unlocks(string path, string alias, string storePassword, string keyPassword)
        {
            KeytoolResult result = Run(
                new[] { "-certreq", "-alias", alias, "-keystore", path, "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY" },
                new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_KEY", keyPassword } });
            if (result.Ok) return true;
            if (Regex.IsMatch(result.Output, "Cannot recover key|Get Key failed|UnrecoverableKey")) return false;
            throw new KeystoreException("Could not check key '" + alias + "': " + result.Error);
        }

        // "keytool -list -v" prints one "Alias name:" section per entry.
        private static List<KeyEntry> ParseEntries(string listing)
        {
            return Regex.Split(listing, "(?m)^Alias name: ").Skip(1).Select(section => new KeyEntry
            {
                Alias = section.Split('\n')[0].TrimEnd('\r'),
                Type = Match(section, @"(?m)^Entry type: (\w+)"),
                Expiry = Match(section, @"(?m)^Valid from: .*? until: (.+?)\r?$"),
                Sha1 = Match(section, "SHA1: ([0-9A-F:]+)"),
                Sha256 = Match(section, "SHA256: ([0-9A-F:]+)"),
                CertificateChain = string.Join(",", Regex.Matches(section, "SHA256: ([0-9A-F:]+)")
                    .Cast<Match>().Select(m => m.Groups[1].Value))
            }).ToList();
        }

        private static string Match(string text, string pattern)
        {
            return Regex.Match(text, pattern).Groups[1].Value;
        }

        private static string AddSuffix(string path, string suffix)
        {
            return Path.Combine(Path.GetDirectoryName(path),
                Path.GetFileNameWithoutExtension(path) + suffix + Path.GetExtension(path));
        }

        private static bool IsPkcs12(string path)
        {
            using (FileStream file = File.OpenRead(path)) return file.ReadByte() == 0x30;   // JKS files start with FE ED
        }

        private static string HashOf(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file));
        }

        private static string FindKeytool()
        {
            var folders = new List<string>();
            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrEmpty(javaHome)) folders.Add(javaHome + @"\bin");
            folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            folders.Add(programFiles + @"\Android\Android Studio\jbr\bin");
            folders.Add(programFiles + @"\Android\Android Studio\jre\bin");
            folders.Add(localAppData + @"\Programs\Android Studio\jbr\bin");
            return folders.Select(f => f.Trim().Trim('"').TrimEnd('\\')).Where(f => f.Length > 0)
                .Select(f => f + @"\keytool.exe").FirstOrDefault(File.Exists);
        }

        private class KeytoolResult
        {
            public bool Ok;
            public string Output;

            public string Error
            {
                get
                {
                    string line = Output.Split('\n').FirstOrDefault(l => l.StartsWith("keytool error"));
                    return (line ?? Output).Trim();
                }
            }
        }

        // Secrets are passed as environment variables of the child process only,
        // so passwords never show up in a process listing.
        private KeytoolResult Run(string[] arguments, Dictionary<string, string> secrets)
        {
            var info = new ProcessStartInfo(keytool)
            {
                Arguments = string.Join(" ", new[] { "-J-Duser.language=en" }.Concat(arguments).Select(Quote)),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var secret in secrets) info.EnvironmentVariables[secret.Key] = secret.Value;

            using (Process process = Process.Start(info))
            {
                process.StandardInput.Close();
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(KeytoolTimeoutMs))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new KeystoreException("keytool did not respond.");
                }
                return new KeytoolResult { Output = stdout.Result + "\n" + stderr.Result, Ok = process.ExitCode == 0 };
            }
        }

        // Windows argument quoting: double backslashes before a quote or the end, escape quotes.
        private static string Quote(string value)
        {
            value = Regex.Replace(value, "(\\\\*)\"", "$1$1\\\"");
            value = Regex.Replace(value, "(\\\\+)$", "$1$1");
            return "\"" + value + "\"";
        }
    }
}
