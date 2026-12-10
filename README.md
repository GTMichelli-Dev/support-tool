# support-tool

Sign-in codes for Foundation's **support** login.

The support login has no password. A technician signs in with a one-time
code made from **their own key**, and every key is issued (signed) by one
company **master key**. Foundation holds only the public half of the master
key, so nothing on a customer's server, and nothing in this repository, is
enough to get in.

- **Each technician has their own key.** Foundation's audit trail records
  who signed in, for example `Support (Jim Smith)`.
- **Keys expire on their own** (90 days by default). Someone who leaves loses
  access when their key runs out; to cut it off sooner, see
  [Revoking a key](#revoking-a-key).
- **A code works once**, for the challenge it answers, within 10 minutes.
- **Customer logins are not affected.** Only the built-in `support` account
  signs in this way.

## For technicians

### 1. Download

Get the build for your computer from
[Releases](https://github.com/GTMichelli-Dev/foundation-support-tool/releases/latest):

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

### 3. Sign in to a site

1. On the site's login page click **Support technician sign-in** (or type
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
  means a new Foundation release.
- **Never commit it, email it or copy it to a customer's server.** Anyone who
  has it and its passphrase can get into every Foundation site.
- The public key goes into Foundation, in
  `web/Foundation.Web/Services/SupportKeys.cs` (`MasterPublicKeys`). It is
  safe to share.

### Give a technician a key

```powershell
support-tool issue --tech "Jim Smith" --days 90
```

You are asked for the master passphrase, then a passphrase for Jim's key.
This writes `jim-smith.fstkey` in the current folder. Send Jim the file, and
the passphrase **another way** (a phone call, not the same email). He can
change the passphrase himself once it is installed.

`--days` is 1 to 366. Re-issue before a key expires. Issuing a new key
doesn't cancel the old one; it simply runs out.

### Revoking a key

A key stops working when it expires. To stop it sooner (a lost laptop,
someone who left on bad terms), add its key id (`support-tool info` on their
key, or the audit trail of any site they signed in to) to `RevokedKeyIds` in
Foundation's `SupportKeys.cs` and ship a Foundation release. Sites refuse it
once they are updated. Short expiry periods are what make this rarely
needed.

### Replacing the master key

Run `support-tool init --force --out new.fstmaster`, add the new public key
to `MasterPublicKeys` **alongside** the old one, release Foundation, issue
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
- Foundation (`Services/SupportAccess.cs`) checks that the certificate was
  signed by a master public key it trusts, that it hasn't expired or been
  revoked, and that the technician's key signed this challenge. The
  challenge is used up on the first try, right or wrong. Every attempt
  goes in the site's audit trail.

The byte layouts are in `Wire` in `src/SupportTool/Program.cs` and must
match `SupportAccess.cs` in Foundation.

## Scripting

Passphrases can be given through `SUPPORT_TOOL_PASSPHRASE` (and
`SUPPORT_TOOL_NEW_PASSPHRASE` when one is being set) instead of the prompt.
Use this only for automated tests with throwaway keys.

## Building

```powershell
dotnet run --project src/SupportTool -- help
```

Tagging `vX.Y.Z` builds Windows, Mac and Linux releases (see
`.github/workflows/release.yml`).
