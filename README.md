# support-tool

Support sign-in codes for company applications: Foundation, and any other
application that adds the [SupportSignIn](#for-an-application) library.

The support login has no password. A technician signs in with a one-time
code made from **their own key**, and every key is issued (signed) by one
company **master key**. Applications hold only the public half of the
master key, so nothing on a customer's server, and nothing in this
repository, is enough to get in.

- **One key per technician, for every application.** All applications trust
  the same master key, and their audit trails record who signed in, for
  example `Support (Jim Smith)`.
- **Keys expire on their own** (30 days by default). Someone who leaves loses
  access when their key runs out; to cut it off sooner, see
  [Revoking a key](#revoking-a-key).
- **A code works once**, for the challenge it answers, within 10 minutes.
- **Customer logins are not affected.** Only the built-in `support` account
  signs in this way.

## For technicians

### 1. Download

Get the build for your computer from
[Releases](https://github.com/GTMichelli-Dev/support-tool/releases/latest):

| Computer | File |
|---|---|
| Windows | `support-tool-win-x64.zip` |
| Mac (Apple silicon) | `support-tool-osx-arm64.tar.gz` |
| Linux | `support-tool-linux-x64.tar.gz` |

**Windows:** unzip it, put your key file (`jim-smith.fstkey`) in the same
folder, and double-click **Install.cmd**. No administrator rights needed. It:

- copies `support-tool.exe` to `%LOCALAPPDATA%\Programs\SupportTool` and adds
  that folder to your PATH, so `support-tool` works in any **new** PowerShell
  or Command Prompt window;
- adds a **Support Tool** shortcut to the desktop and Start menu;
- installs the `.fstkey` file it finds beside it, then deletes that copy.

To remove it, double-click **Uninstall.cmd** (your key is kept; remove it
first from the menu if you want it gone).

**Mac and Linux:** unzip it somewhere on your PATH. It is a single file and
needs nothing else installed.

### The menu

Double-click **Support Tool**, or run `support-tool` with nothing after it:

```
  1  Make a sign-in code
  2  Install a key file
  3  Show my key
  4  Change my passphrase
  5  Remove my key from this PC
  6  Create a key for a technician    (only where the master key is)
  Q  Quit
```

Every choice does the same as the command below it in this README.

### 2. Install your key

Install.cmd does this for you when the key file is beside it; otherwise use
menu choice 2, or:

You get two things from whoever manages support access, by two different
routes: a key file (`jim-smith.fstkey`) and its passphrase.

```powershell
support-tool install jim-smith.fstkey
```

This saves it as your default key in `%USERPROFILE%\.support-tool\`
(`~/.support-tool/` on Mac and Linux). Then delete the copy you were sent.
You can choose your own passphrase at any time:

```powershell
support-tool passphrase
```

To take your key off a computer: menu choice 5, or `support-tool remove`.

### 3. Sign in to an application

1. On the application's login page click **Support technician sign-in** (or type
   `support` as the username). The page shows a challenge like `K7Q2-9F4M`.
2. On your computer run:

   ```powershell
   support-tool code K7Q2-9F4M
   ```

   Type your passphrase. A response code starting `FST1-` is printed and, on
   Windows, copied to the clipboard.
3. Paste it into **Response code** and click **Sign In as Support**.

The challenge is good for one try within 10 minutes. If it fails or runs
out, the page shows a new challenge: run `code` again with it. A support
sign-in lasts until the browser is closed, at most 12 hours.

`support-tool info` shows whose key you have and when it expires. Ask for a
new one before then.

## For whoever manages support access

### Once: create the master key

```powershell
support-tool init
```

Choose a strong passphrase. This writes
`%USERPROFILE%\.support-tool\master.fstmaster` and prints the **public key**.

- **Back up `master.fstmaster` and its passphrase** in the company password
  vault. Without it no new technician keys can be issued, and replacing it
  means a new release of every application.
- **Never commit it, email it or copy it to a customer's server.** Anyone who
  has it and its passphrase can get into every company application.
- The public key goes in `src/SupportSignIn/CompanyKeys.cs`
  (`MasterPublicKeys`), which every application builds in. It is safe to
  share.

### Give a technician a key

```powershell
support-tool issue --tech "Jim Smith"
```

You are asked how many days the key lasts (Enter for 30), the master
passphrase, then a passphrase for Jim's key. `--days 60` skips the question.
This writes `jim-smith.fstkey` in the current folder. Send Jim the file, and
the passphrase **another way** (a phone call, not the same email). He can
change the passphrase himself once it is installed.

`--days` is 1 to 366. Re-issue before a key expires. Issuing a new key
doesn't cancel the old one; it simply runs out.

### Revoking a key

A key stops working when it expires. To stop it sooner (a lost laptop,
someone who left), find its key id: `support-tool info` on their key, or
`Key …` on their sign-ins in any site's audit trail. Then:

1. **Online list (minutes, no deploy).** Add a line to
   [`revoked-keys.txt`](revoked-keys.txt) on the main branch, for example by
   editing it on GitHub:

   ```
   0c7a580ff91c49c5   Jim Smith, left 2026-12-10
   ```

   Every application that can reach GitHub fetches the list when it starts
   and every 10 minutes, and refuses the key from then on. A site saves the
   last list it fetched, so the key stays refused after a restart even
   without internet. A site that has *never* fetched the list (no internet
   since it was installed) doesn't know about it: for those, step 2.
2. **Built-in list (at the next deploy).** Also add the id to `RevokedKeyIds`
   in `src/SupportSignIn/CompanyKeys.cs` and release. Applications built with
   it refuse the key whether or not they are online.

Removing a line from `revoked-keys.txt` lets the key in again, so only
people you trust with support access should be able to push to this
repository.

### Replacing the master key

Run `support-tool init --force --out new.fstmaster`, add the new public key
to `MasterPublicKeys` **alongside** the old one, release every application, issue
everyone new keys from the new master, then remove the old public key in a
later release.

## How it works

- The master key and every technician key are ECDSA P-256. Private keys are
  stored encrypted (PKCS#8, AES-256, PBKDF2-SHA256 600,000 rounds) under
  their passphrase.
- `issue` signs `foundation-support-cert-v1 \n keyId \n name \n issued \n
  expires \n techPublicKey` with the master key: the technician's
  certificate.
- `code` signs `foundation-support-code-v1 \n CHALLENGE \n keyId` with the
  technician's key, and packs that signature with the certificate into the
  `FST1-` code (base64url JSON).
- The application (`SupportVerifier` in SupportSignIn) checks that the
  certificate was signed by a master public key it trusts, that it hasn't
  expired or been revoked, and that the technician's key signed this
  challenge. The challenge is used up on the first try, right or wrong.

The byte layouts are in `Wire` in `src/SupportTool/Program.cs` and in
`SupportVerifier`; `tests/SupportSignIn.Tests` makes codes with the tool and
checks them with the library, so the two can't drift apart unnoticed. The
`foundation-support-…-v1` labels inside them are part of the format, kept so
keys already issued go on working.

## For an application

`src/SupportSignIn` is a small .NET 8 library with no dependencies. It has
the company master public key and revoked-key list built in
(`CompanyKeys.cs`), so an application only shows a challenge and checks the
answer.

Add it as a git submodule and reference the project:

```powershell
git submodule add https://github.com/GTMichelli-Dev/support-tool.git external/support-tool
dotnet add reference external/support-tool/src/SupportSignIn/SupportSignIn.csproj
```

Keep one verifier for the life of the application; it remembers the
challenges it handed out:

```csharp
builder.Services.AddSingleton(new SupportVerifier("My App"));

// Support sign-in page:
var challenge = verifier.NewChallenge();        // "K7Q2-9F4M", or null if flooded

// Form post:
var tech = verifier.Verify(challenge, responseCode, out var error);
if (tech == null) { /* show error, and a new challenge */ }
else { /* sign in as support; record tech.Name and tech.KeyId in the audit trail */ }
```

`new SupportVerifier("My App")` also follows the online revoked-key list.
To keep the last copy across restarts, give it somewhere to save it:

```csharp
new SupportVerifier(new SupportVerifierOptions
{
    AppName = "My App",
    RevocationCachePath = Path.Combine(dataFolder, "support-revoked-keys.txt"),
    Log = Console.WriteLine
});
```

The site needs outbound HTTPS to `raw.githubusercontent.com` for the online
list; without it, only the built-in list applies.

The application decides the rest: which account is "support", how long the
session lasts (Foundation: until the browser closes, 12 hours at most), and
writing every attempt, accepted or refused, to its audit trail. Link
technicians to `CompanyKeys.ToolUrl` for the tool.

After a key is revoked, update the submodule
(`git submodule update --remote external/support-tool`) and release.

## Scripting

Passphrases can be given through `SUPPORT_TOOL_PASSPHRASE` (and
`SUPPORT_TOOL_NEW_PASSPHRASE` when one is being set) instead of the prompt.
Use this only for automated tests with throwaway keys.

## Building

```powershell
dotnet run --project src/SupportTool -- help
dotnet test tests/SupportSignIn.Tests
```

Tagging `vX.Y.Z` builds Windows, Mac and Linux releases (see
`.github/workflows/release.yml`).
