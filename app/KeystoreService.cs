// Keystore checks, comparisons and updates, done through Java's keytool.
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

    /// <summary>Result of letting a private key make a signature and checking it against the key's certificate.</summary>
    public enum KeyTest { NotTested, Passed, Failed }

    public class KeyEntry
    {
        public string Alias, Type, Expiry, Sha1, Sha256;
        public string CertificateChain;     // SHA-256 of every certificate, used to prove nothing was lost
        public KeyPasswordState PasswordState;
        public string Password;             // the password that unlocks this key, when known
        public string SigningRequest;       // signed by the private key; made while unlocking it
        public KeyTest Test;

        public bool IsPrivateKey { get { return Type == "PrivateKeyEntry"; } }
        public bool IsUnlocked { get { return Password != null; } }
        public KeyEntry Clone() { return (KeyEntry)MemberwiseClone(); }
    }

    /// <summary>Two keys shown next to each other. One side is null if the other file has no key left to show.</summary>
    public class KeyMatch
    {
        public KeyEntry First, Second;
        public bool IsSame { get { return First != null && Second != null && First.Sha256 == Second.Sha256; } }
    }

    public class KeystoreComparison
    {
        public readonly string FirstPath, SecondPath;
        public readonly List<KeyMatch> Matches = new List<KeyMatch>();

        private IEnumerable<KeyEntry> Keys { get { return Matches.SelectMany(m => new[] { m.First, m.Second }).Where(k => k != null); } }
        public int SameCount { get { return Matches.Count(m => m.IsSame); } }
        public bool AllSame { get { return SameCount == Matches.Count; } }
        public bool AllTested { get { return Keys.All(k => k.Test == KeyTest.Passed); } }
        public bool AnyBroken { get { return Keys.Any(k => k.Test == KeyTest.Failed); } }

        public KeystoreComparison(string firstPath, List<KeyEntry> first, string secondPath, List<KeyEntry> second)
        {
            FirstPath = firstPath;
            SecondPath = secondPath;
            List<KeyEntry> firstLeft = first.ToList(), secondLeft = second.ToList();

            // Keys with the same certificate belong together, first those that also have the same alias.
            // A file can hold the same key under two aliases, so a key may be matched twice.
            foreach (KeyEntry key in first.OrderByDescending(k => second.Any(s => s.Alias == k.Alias && s.Sha256 == k.Sha256)))
            {
                KeyEntry match = second.Where(k => k.Sha256 == key.Sha256)
                    .OrderByDescending(k => secondLeft.Contains(k)).ThenByDescending(k => k.Alias == key.Alias).FirstOrDefault();
                if (match == null) continue;
                Matches.Add(new KeyMatch { First = key, Second = match });
                firstLeft.Remove(key);
                secondLeft.Remove(match);
            }
            foreach (KeyEntry key in secondLeft.ToList())
            {
                KeyEntry match = first.FirstOrDefault(k => k.Sha256 == key.Sha256);
                if (match == null) continue;
                Matches.Add(new KeyMatch { First = match, Second = key });
                secondLeft.Remove(key);
            }
            // What is left has no counterpart; show it side by side as different.
            for (int i = 0; i < Math.Max(firstLeft.Count, secondLeft.Count); i++)
                Matches.Add(new KeyMatch { First = firstLeft.ElementAtOrDefault(i), Second = secondLeft.ElementAtOrDefault(i) });
        }
    }

    public class UpdateResult
    {
        public string UpdatedPath, Alias;       // Alias is the changed key's alias before the update, if one key was changed
        public KeystoreComparison Comparison;   // the original file against the updated one
    }

    public class KeystoreService
    {
        public const string Pkcs12KeyPasswordNote =
            "This is a PKCS12 keystore, where the key password is always the same as the keystore password. Use Update > Password to change both.";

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

        /// <summary>key.jks becomes key_updated.jks, then key_updated_2.jks, key_updated_3.jks and so on.</summary>
        public static string UpdatedPathFor(string path)
        {
            Match earlier = Regex.Match(Path.GetFileNameWithoutExtension(path), @"\A(.+_updated)(?:_(\d{1,4}))?\z");
            if (!earlier.Success) return AddSuffix(path, "_updated");
            int number = earlier.Groups[2].Success ? int.Parse(earlier.Groups[2].Value) + 1 : 2;
            return Path.Combine(Path.GetDirectoryName(path), earlier.Groups[1].Value + "_" + number + Path.GetExtension(path));
        }

        /// <summary>Whether the file is a PKCS12 keystore, where the keystore and its keys share one password. False if unreadable.</summary>
        public static bool IsPkcs12(string path)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using (FileStream file = File.OpenRead(path)) return file.ReadByte() == 0x30;   // JKS files start with FE ED
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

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
        /// Compares the signing keys of two keystores. Every key that can be unlocked is also tested by making a
        /// signature with it, so a private key that does not belong to its certificate is noticed.
        /// </summary>
        public KeystoreComparison Compare(string firstPath, string firstPassword, string firstKeyPassword,
            string secondPath, string secondPassword, string secondKeyPassword)
        {
            List<KeyEntry> first = OpenForComparison("First file", firstPath, firstPassword, firstKeyPassword);
            List<KeyEntry> second = OpenForComparison("Second file", secondPath, secondPassword, secondKeyPassword);
            return new KeystoreComparison(firstPath, first, secondPath, second);
        }

        private List<KeyEntry> OpenForComparison(string name, string path, string storePassword, string keyPassword)
        {
            try
            {
                List<KeyEntry> keys = Verify(path, storePassword, keyPassword);
                if (keys.Count == 0) throw new KeystoreException("This keystore has no private key, so it cannot sign apps.");
                TestKeys(keys);
                return keys;
            }
            catch (KeystoreException ex) { throw new KeystoreException(name + ": " + ex.Message); }
        }

        // --- Updates. Each one changes a single thing and saves the result as a new file. ---

        /// <summary>Changes the keystore password. In a PKCS12 file the key password changes with it.</summary>
        public UpdateResult ChangeStorePassword(string path, string storePassword, string keyPassword, string newPassword, bool replaceExisting)
        {
            return Update(path, storePassword, keyPassword, replaceExisting, draft =>
            {
                RequireOk("Changing the keystore password failed: ", Run(
                    new[] { "-storepasswd", "-keystore", draft.Path, "-storepass:env", "KS_STORE", "-new:env", "KS_NEW" },
                    new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_NEW", newPassword } }));
                draft.StorePassword = newPassword;
                if (draft.IsPkcs12) foreach (KeyEntry key in draft.Keys) key.Password = newPassword;
            });
        }

        /// <summary>Changes the password of one key. alias may be null when the keystore has only one key.</summary>
        public UpdateResult ChangeKeyPassword(string path, string storePassword, string keyPassword, string alias, string newKeyPassword, bool replaceExisting)
        {
            return Update(path, storePassword, keyPassword, replaceExisting, draft =>
            {
                if (draft.IsPkcs12) throw new KeystoreException(Pkcs12KeyPasswordNote);
                KeyEntry key = FindKey(draft, alias);
                string oldKeyPassword = key.Password;
                if (oldKeyPassword == newKeyPassword) throw new KeystoreException("The new password is the same as the current one.");
                RequireOk("Changing the password of key '" + key.Alias + "' failed: ", Run(
                    new[] { "-keypasswd", "-alias", key.Alias, "-keystore", draft.Path,
                            "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY", "-new:env", "KS_NEW" },
                    new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_KEY", oldKeyPassword }, { "KS_NEW", newKeyPassword } }));
                if (Unlock(draft.Path, key.Alias, storePassword, oldKeyPassword) != null)
                    throw new KeystoreException("The old key password still unlocks the changed copy.");
                key.Password = newKeyPassword;
            });
        }

        /// <summary>Renames one key. alias may be null when the keystore has only one key.</summary>
        public UpdateResult RenameAlias(string path, string storePassword, string keyPassword, string alias, string newAlias, bool replaceExisting)
        {
            return Update(path, storePassword, keyPassword, replaceExisting, draft =>
            {
                KeyEntry key = FindKey(draft, alias);
                string name = newAlias.ToLowerInvariant();      // Java keystores store aliases in lowercase
                if (key.Alias == name) throw new KeystoreException("The new alias is the same as the current one (upper and lower case do not matter).");
                if (draft.Entries.Any(e => e.Alias == name)) throw new KeystoreException("This file already has an entry named '" + name + "'.");
                RequireOk("Renaming key '" + key.Alias + "' failed: ", Run(
                    new[] { "-changealias", "-alias", key.Alias, "-destalias", name, "-keystore", draft.Path,
                            "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY" },
                    new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_KEY", key.Password } }));
                key.Alias = name;
            });
        }

        // The working copy. Its entries and passwords describe what the file should contain after the change.
        private class Draft
        {
            public string Path, StorePassword, ChangedAlias;
            public bool IsPkcs12;
            public List<KeyEntry> Entries;
            public IEnumerable<KeyEntry> Keys { get { return Entries.Where(e => e.IsPrivateKey); } }
        }

        // Applies a change to a "_temp" copy, verifies it, compares its signature with the original, then renames
        // it to "_updated". The original is only read.
        private UpdateResult Update(string path, string storePassword, string keyPassword, bool replaceExisting, Action<Draft> change)
        {
            string temp = TempPathFor(path);
            string updated = UpdatedPathFor(path);
            if (!replaceExisting && File.Exists(updated)) throw new KeystoreException("This file already exists: " + updated);

            File.Copy(path, temp, replaceExisting);
            try
            {
                File.SetAttributes(temp, FileAttributes.Normal);
                if (HashOf(temp) != HashOf(path)) throw new KeystoreException("The temp copy does not match the original file.");

                var draft = new Draft
                {
                    Path = temp, StorePassword = storePassword, IsPkcs12 = IsPkcs12(temp), Entries = OpenAndUnlock(temp, storePassword, keyPassword)
                };
                RequireChangeable(draft);
                List<KeyEntry> before = draft.Keys.Select(k => k.Clone()).ToList();
                change(draft);
                List<KeyEntry> after = RequireChanged(draft, storePassword);

                TestKeys(before);
                TestKeys(after);
                var comparison = new KeystoreComparison(path, before, updated, after);
                if (!comparison.AllSame || comparison.AnyBroken)
                    throw new KeystoreException("The changed copy does not have the same signature as the original.");

                if (File.Exists(updated) && replaceExisting) File.Replace(temp, updated, null);
                else File.Move(temp, updated);
                return new UpdateResult { UpdatedPath = updated, Alias = draft.ChangedAlias, Comparison = comparison };
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        // Keys that stay locked are allowed as long as another key can be used; they are carried over untouched.
        private static void RequireChangeable(Draft draft)
        {
            if (!draft.Keys.Any())
                throw new KeystoreException("This keystore has no private key, so it is not an app signing key.");
            if (draft.Entries.Any(e => !e.IsPrivateKey && e.Type != "trustedCertEntry"))
                throw new KeystoreException("This keystore holds other kinds of secrets that this app cannot safely change.");
            KeyEntry separate = draft.Keys.FirstOrDefault(k => k.PasswordState != KeyPasswordState.SameAsKeystore);
            if (draft.IsPkcs12 && separate != null)
                throw new KeystoreException("Key '" + separate.Alias + "' has a separate password inside a PKCS12 file, which keytool cannot change.");
            // A key password that fits one key is fine; one that fits none is a mistake.
            KeyEntry wrong = draft.Keys.FirstOrDefault(k => k.PasswordState == KeyPasswordState.OwnPasswordWrong);
            if (wrong != null && draft.Keys.All(k => k.PasswordState != KeyPasswordState.OwnPasswordValid))
                throw new KeystoreException("The key password for '" + wrong.Alias + "' is wrong.");
            if (draft.Keys.All(k => !k.IsUnlocked)) throw LockedKey(draft.Keys.First());
        }

        private static KeystoreException LockedKey(KeyEntry key)
        {
            return new KeystoreException("Key '" + key.Alias + "' has its own password. Enter it in the \"Key password\" box.");
        }

        private static KeyEntry FindKey(Draft draft, string alias)
        {
            List<KeyEntry> matches = draft.Keys.Where(k => alias == null || k.Alias == alias).ToList();
            if (matches.Count > 1) throw new KeystoreException("This file has several keys. Click Verify, then choose one.");
            if (matches.Count == 0) throw new KeystoreException("The key '" + alias + "' was not found in this file.");
            if (!matches[0].IsUnlocked) throw LockedKey(matches[0]);
            draft.ChangedAlias = matches[0].Alias;
            return matches[0];
        }

        // Reads the changed copy again and returns its keys. Throws if anything is not as the draft describes it.
        private List<KeyEntry> RequireChanged(Draft draft, string oldStorePassword)
        {
            RequireOk("The password does not open the changed copy: ", List(draft.Path, draft.StorePassword));
            if (draft.StorePassword != oldStorePassword && List(draft.Path, oldStorePassword).Ok)
                throw new KeystoreException("The old password still opens the changed copy.");

            string[] keyPasswords = draft.Keys.Where(k => k.IsUnlocked).Select(k => k.Password).Distinct().ToArray();
            List<KeyEntry> after = OpenAndUnlock(draft.Path, draft.StorePassword, keyPasswords);
            if (Describe(after) != Describe(draft.Entries)) throw new KeystoreException("The changed copy does not contain the expected keys.");
            foreach (KeyEntry key in draft.Keys.Where(k => k.IsUnlocked))
                if (after.First(e => e.Alias == key.Alias).Password != key.Password)
                    throw new KeystoreException("The password does not unlock key '" + key.Alias + "' in the changed copy.");
            return after.Where(e => e.IsPrivateKey).ToList();
        }

        private static string Describe(IEnumerable<KeyEntry> entries)
        {
            return string.Join("\n", entries.Select(e => e.Alias + "|" + e.Type + "|" + e.CertificateChain)
                .OrderBy(s => s, StringComparer.Ordinal));
        }

        // --- Reading keystores ---

        // Every key is tried with the keystore password first, then with each of the key passwords.
        private List<KeyEntry> OpenAndUnlock(string path, string storePassword, params string[] keyPasswords)
        {
            KeytoolResult list = List(path, storePassword);
            if (!list.Ok)
            {
                if (list.Output.Contains("password was incorrect")) throw new KeystoreException("The keystore password is wrong.");
                throw new KeystoreException("Could not read this file as a keystore, so the password was not checked.\r\n" + list.Error);
            }

            string[] candidates = keyPasswords.Where(p => !string.IsNullOrEmpty(p) && p != storePassword).ToArray();
            List<KeyEntry> entries = ParseEntries(list.Output);
            foreach (KeyEntry key in entries.Where(e => e.IsPrivateKey))
            {
                key.PasswordState = candidates.Length == 0 ? KeyPasswordState.OwnPasswordMissing : KeyPasswordState.OwnPasswordWrong;
                foreach (string password in new[] { storePassword }.Concat(candidates))
                {
                    key.SigningRequest = Unlock(path, key.Alias, storePassword, password);
                    if (key.SigningRequest == null) continue;
                    key.Password = password;
                    key.PasswordState = password == storePassword ? KeyPasswordState.SameAsKeystore : KeyPasswordState.OwnPasswordValid;
                    break;
                }
            }
            return entries;
        }

        private KeytoolResult List(string path, string storePassword)
        {
            return Run(new[] { "-list", "-v", "-keystore", path, "-storepass:env", "KS_STORE" },
                new Dictionary<string, string> { { "KS_STORE", storePassword } });
        }

        // Creating a signing request forces keytool to unlock the private key and sign with it.
        // Returns the request, or null if the key password is wrong.
        private string Unlock(string path, string alias, string storePassword, string keyPassword)
        {
            KeytoolResult result = Run(
                new[] { "-certreq", "-alias", alias, "-keystore", path, "-storepass:env", "KS_STORE", "-keypass:env", "KS_KEY" },
                new Dictionary<string, string> { { "KS_STORE", storePassword }, { "KS_KEY", keyPassword } });
            if (result.Ok) return result.StandardOutput;
            if (Regex.IsMatch(result.Output, "Cannot recover key|Get Key failed|UnrecoverableKey")) return null;
            throw new KeystoreException("Could not check key '" + alias + "': " + result.Error);
        }

        // A signing request holds the public key from the certificate and a signature made by the private key.
        // Reading it back makes keytool check that signature, which only works if the two belong together.
        private void TestKeys(IEnumerable<KeyEntry> keys)
        {
            foreach (KeyEntry key in keys.Where(k => k.IsUnlocked))
            {
                // The line break keeps a byte order mark, which .NET may send first, away from the request's first line.
                KeytoolResult result = Run(new[] { "-printcertreq" }, new Dictionary<string, string>(), "\n" + key.SigningRequest);
                if (!result.Ok && !Regex.IsMatch(result.Output, "SignatureException|InvalidKeyException"))
                    throw new KeystoreException("Could not test key '" + key.Alias + "': " + result.Error);
                key.Test = result.Ok ? KeyTest.Passed : KeyTest.Failed;
            }
        }

        // "keytool -list -v" prints one "Alias name:" section per entry.
        private static List<KeyEntry> ParseEntries(string listing)
        {
            return Regex.Split(listing, "(?m)^Alias name: ").Skip(1).Select(section => new KeyEntry
            {
                Alias = section.Split('\n')[0].TrimEnd('\r'),
                Type = Find(section, @"(?m)^Entry type: (\w+)"),
                Expiry = Find(section, @"(?m)^Valid from: .*? until: (.+?)\r?$"),
                Sha1 = Find(section, "SHA1: ([0-9A-F:]+)"),
                Sha256 = Find(section, "SHA256: ([0-9A-F:]+)"),
                CertificateChain = string.Join(",", Regex.Matches(section, "SHA256: ([0-9A-F:]+)")
                    .Cast<Match>().Select(m => m.Groups[1].Value))
            }).ToList();
        }

        private static string Find(string text, string pattern)
        {
            return Regex.Match(text, pattern).Groups[1].Value;
        }

        private static string AddSuffix(string path, string suffix)
        {
            return Path.Combine(Path.GetDirectoryName(path),
                Path.GetFileNameWithoutExtension(path) + suffix + Path.GetExtension(path));
        }

        private static string HashOf(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file));
        }

        // --- Running keytool ---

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
            public int ExitCode;
            public string StandardOutput, StandardError;

            public bool Ok { get { return ExitCode == 0; } }
            public string Output { get { return StandardOutput + "\n" + StandardError; } }

            public string Error
            {
                get
                {
                    string line = Output.Split('\n').FirstOrDefault(l => l.StartsWith("keytool error"));
                    string error = (line ?? Output).Trim();
                    return error.Length > 0 ? error : "keytool stopped without a message (exit code " + ExitCode + ").";
                }
            }
        }

        private static void RequireOk(string problem, KeytoolResult result)
        {
            if (!result.Ok) throw new KeystoreException(problem + result.Error);
        }

        // Secrets are passed as environment variables of the child process only,
        // so passwords never show up in a process listing.
        private KeytoolResult Run(string[] arguments, Dictionary<string, string> secrets, string input = "")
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
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                process.StandardInput.Write(input);
                process.StandardInput.Close();
                if (!process.WaitForExit(KeytoolTimeoutMs))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new KeystoreException("keytool did not respond.");
                }
                return new KeytoolResult { StandardOutput = stdout.Result, StandardError = stderr.Result, ExitCode = process.ExitCode };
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
