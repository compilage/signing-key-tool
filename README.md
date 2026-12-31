# Signing Key Tool

A small Windows app for Android developers. It checks whether the password of an app signing key is correct, compares two keystores, changes passwords, and renames the key alias. Everything happens on your own PC, and your original key file is never modified.

![Dashboard in dark mode](docs/images/dashboard-dark.png)

## Features

- **Verify a password** for the keystore and for each key inside it.
- **See key details:** alias, expiry date, and SHA-1 and SHA-256 fingerprints, each with a copy button.
- **Compare two keystores** to see whether they hold the same signing key, even if the file type, passwords or aliases differ.
- **Update one thing at a time:** the keystore password, the password of a single key, or a key alias.
- **Proof after every update:** the old and the new file are shown side by side, to confirm that the signature is the same.
- **Safe by design:** changes are made to a copy, verified, and saved as a new file.
- **Light and dark themes**, starting with your Windows setting.
- **Two terminal scripts** if you prefer the command line.

It opens `.jks`, `.keystore`, `.p12` and `.pfx` files in JKS or PKCS12 format.

| Compare keys | After an update |
|---|---|
| ![Compare keys screen in light mode](docs/images/compare-light.png) | ![Update complete screen](docs/images/result-dark.png) |

## Requirements

- 64-bit Windows 10 or 11
- Java's `keytool`, which comes with any JDK and with Android Studio

The tool looks for `keytool` in `JAVA_HOME`, then in your `PATH`, then in the default Android Studio folders. The sidebar shows whether it was found. The app was developed and tested on Windows 11 with JDK 21.

## Download

**[Download SigningKeyTool.exe](https://github.com/compilage/signing-key-tool/releases/latest/download/SigningKeyTool.exe)** and double-click it. There is nothing to install.

Windows may show a "Windows protected your PC" message, because the app is new and not code-signed. To continue, choose **More info > Run anyway**. Each [release](https://github.com/compilage/signing-key-tool/releases) lists the file's SHA-256 hash so you can check your download, or you can build the app yourself.

## Build it yourself

The app is built with the C# compiler that is included in Windows, so you don't need Visual Studio or any other download.

1. Download the code with **Code > Download ZIP** and extract it, or clone it:

   ```
   git clone https://github.com/compilage/signing-key-tool.git
   ```

2. Double-click `build-app.bat`. It creates `SigningKeyTool.exe` in the same folder in a few seconds.
3. Double-click `SigningKeyTool.exe`.

## Using the app

### Verify a password

1. Open **Verify password** and choose your key file.
2. Type the current password and click **Verify**.
3. If the key has its own password, the app tells you. Enter it under **Key password** and verify again.

You can compare the fingerprints with the ones in Google Play Console to confirm that you have the right key.

### Compare two keys

1. Open **Compare keys** and choose both files.
2. Type the password of each file, and the key password if it is different. Click **Compare**.

| Result | Meaning |
|---|---|
| Same signature | Both files hold the same signing key. |
| Different signature | These are different keys. An app signed with one can't be updated with the other. |
| Partly the same | The files share a key, but at least one of them also holds another key. |
| Same certificate | The certificates match, but a private key could not be tested because its password was missing or wrong. |
| A private key does not belong to its certificate | The file is damaged or was put together wrongly. Don't sign with it. |

The app compares the certificates and also lets each private key make a test signature, which must match its certificate.

### Update a password or alias

Open **Update** in the sidebar and choose what to change:

| Screen | What it changes |
|---|---|
| **Password** | The password of the keystore file. In a PKCS12 file, the key password changes with it. |
| **Key password** | The password of a single key. Only for JKS files, because PKCS12 files use one password for both. |
| **Alias** | The name of a key. |

Choose your key file, type the current password and fill in the new value. If the file holds several keys, click **Verify** first and choose the key. After saving, the app compares the original with the new file and shows whether they have the same signature.

The result is a new file next to the original:

| File | Contents |
|---|---|
| `production_key.jks` | Your original, unchanged |
| `production_key_updated.jks` | The same key with your change |

To change something else as well, click **Use the new file** first, so that the earlier change is kept. The next file is then named `production_key_updated_2.jks`, and so on. The app asks before it replaces an existing file.

### After a change

Point your builds at the new file and update the values that changed. For example, in `key.properties`:

```properties
storeFile=production_key_updated.jks
storePassword=your-keystore-password
keyAlias=your-key-alias
keyPassword=your-key-password
```

Do the same in Android Studio and in your CI secrets, if you use them. The key and its certificate stay the same, so your app keeps its signing identity and you can still publish updates.

The original file still opens with the old password. If you changed the password because it leaked, don't leave the original where others can reach it.

## Terminal scripts

Double-click a `.bat` file, or run the PowerShell script directly:

| Script | What it does |
|---|---|
| `verify-keystore` | Checks the keystore password and each key's password |
| `change-keystore-password` | Changes the password and saves the result as `_updated` |

```powershell
.\verify-keystore.ps1
.\change-keystore-password.ps1 -KeystorePath C:\keys\production_key.jks
```

Without `-KeystorePath`, a file window opens. Exit codes make the scripts usable from other scripts:

| Script | 0 | 1 | 2 |
|---|---|---|---|
| `verify-keystore` | Valid | Invalid | Cancelled or could not check |
| `change-keystore-password` | Changed | Not changed | - |

## How your key is protected

- **The original is only read.** All work happens on a `_temp` copy in the same folder, which is removed if anything fails or you cancel.
- **The copy is verified before it is kept.** The new password must open it, the old one must no longer work, and it must have the same signature as the original.
- **Passwords are never saved.** They are given to `keytool` through the environment of that one process, so they don't appear in command lines or log files.
- **No network use.** The app makes no connections. The links on the About page open in your browser or mail app.

A signing key is hard or impossible to replace, so keep a backup of it somewhere safe, whichever tool you use.

## Good to know

- In a JKS file, changing the keystore password leaves the key password as it is. The `change-keystore-password` script sets both to the new password.
- Aliases are stored in lowercase, because Java keystores do that. New aliases can use English letters, digits, spaces, dots, dashes and underscores.
- New passwords need at least 6 characters and can use English letters, digits and symbols.
- The app has one **Key password** box. If a file holds several keys that each have a *different* password, the app can update it, but it can only test the keys that this password opens.
- The tool can't recover a forgotten password.

## Troubleshooting

| Problem | Solution |
|---|---|
| "Java not found" in the sidebar | Install a JDK or Android Studio, or set `JAVA_HOME` to your JDK folder, then restart the app. |
| "Could not read this file as a keystore" | The file is not a JKS or PKCS12 keystore, or it is damaged. If it was created by a newer Java version, try a newer JDK. |
| "The process cannot access the file" | Another program has the file open. Close it and try again. |
| A `_temp` file was left behind | The tool was forced to close halfway. You can delete the file. |
| "Build failed" while the app is open | Close the app and run `build-app.bat` again. |

## Project structure

| Path | Purpose |
|---|---|
| `app/KeystoreService.cs` | Checks, compares and updates keystores with `keytool` |
| `app/MainWindow.cs`, `app/MainWindow.xaml` | The window: behavior and layout |
| `app/Styles.xaml`, `app/Controls.cs` | Control styles and custom controls |
| `app/App.cs` | Startup and the light and dark themes |
| `app/Motion.cs` | Animations |
| `build-app.bat` | Builds `SigningKeyTool.exe` |

The compiler included in Windows supports C# 5, so newer language features won't build.

## Contributing

Bug reports and pull requests are welcome in [Issues](https://github.com/compilage/signing-key-tool/issues). Never attach a real signing key or share its password. If a problem needs a file to show it, create a test key instead.

## License

Released under the [MIT License](LICENSE). You can use, change and share the tool and its code, including in commercial projects, as long as you keep the copyright and license notice. It comes without a warranty.

## Contact

Made by [Compilage](https://compilage.com), developed by Satyajeet Kashyap.
Email: [compilage.dev@gmail.com](mailto:compilage.dev@gmail.com)
