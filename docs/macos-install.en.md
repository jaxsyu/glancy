# Install and update Glancy on Mac

English · [简体中文](macos-install.md) · [Glancy](../README.md)

Glancy has not been released to the public. This guide covers internal test builds for **Macs with Apple silicon** provided directly by the maintainer. The app uses an ad hoc signature and has not been notarized by Apple. macOS may block it. If you are unsure about the source or uncomfortable with the risk, stop here.

## Choose the interface language

Current development builds follow the macOS language for Glancy by default. If neither supported language matches, Glancy uses English. Press **⌘,** and open **Glancy → Settings… → General → Language** (设置… → 通用 → 语言). Choose **English** or **简体中文**. Choose **System Default** (跟随系统) to follow macOS again. Glancy saves your choice and updates its menus and open windows immediately. Your reading position and search stay in place. System dialogs follow macOS.

The earlier internal A/B test packages, 0.1.0 (1) and 0.1.0 (2), have a Chinese interface and no language picker. Chinese labels in parentheses below help identify controls in those builds.

## First installation

If you already have Glancy, start with [Update or reinstall](#update-or-reinstall).

1. **Keep the original ZIP.** Obtain the ZIP and its checksum file from a trusted source. The checksum file has the full ZIP filename with `.sha256` appended, so its name ends in `.zip.sha256`. If the browser extracted the app and discarded the ZIP, download it again and keep the archive. Verify the ZIP before opening the app.
2. **Check the archive.** Open the checksum file in TextEdit. Confirm that the filename inside matches the ZIP. In a new Terminal window, type `/usr/bin/shasum -a 256`, press Space once, drag the **ZIP** into the window and press Return. Compare the first 64 hexadecimal characters of the output with the checksum file.

   **Stop and contact the provider if you cannot read either file, the filenames differ or the digests do not match exactly.** A matching checksum verifies the archive against the supplied digest. It cannot verify who sent it.
3. **Install the whole app.** Double-click the ZIP in Finder. If you know the browser already extracted the app from this exact archive, you can use that copy. Drag the complete `Glancy.app` from Downloads to Applications. If asked for authorization, check that the request is for writing to Applications.
4. **Open Glancy from Applications.** Double-click the app. If macOS blocks it, [check the warning](#if-macos-blocks-glancy). The app already includes the helpers for syntax highlighting, diagrams and math.

**Before opening or previewing a document**, decide whether you want to allow remote images. They load by default. Image hosts may learn your IP address and access time before you scroll to an image, both in the reader and in Finder previews. To disable requests, open **Glancy → Settings… → Privacy** (设置… → 隐私) and turn off **Automatically Load Remote Images** (自动加载远程图片).

Press **⌘O** or drop a Markdown or PDF file into the window. Earlier test builds could reopen local samples offline after an online first launch. A first launch without a connection remains unverified.

## Preview Markdown in Finder

Starting with build 5, the regular app includes a Quick Look extension. Open Glancy once from Applications, then quit. Select a downloaded `.md` or `.markdown` file in Finder and press Space. Press Space again to close the preview. Starting with build 9, the preview uses the reader’s default layout with syntax colors, diagrams, math, rich tables and collapsible details. A notice appears when a long file exceeds preview limits. Previewing opens no reading window and saves no recent documents or reading positions. PDFs keep their system preview.

Starting with build 10, the extension declares read-only exceptions for the current user’s home, the Shared folder, mounted volumes and `/private/tmp/`. It loads only explicitly referenced local images in the same folder, a subfolder or a sibling folder, such as `../assets/chart.png`. It never scans folders. macOS may ask for permission the first time the extension loads pictures from protected folders such as Desktop. You can still read the text if you decline. The preview explains missing, inaccessible or undownloaded images in place.

Starting with build 11, Finder previews respect **Automatically Load Remote Images** even when Glancy is closed. Like the reader, Quick Look prioritizes visible and nearby public HTTPS images. With spare capacity, it can start loading the first valid remote image as soon as you open the preview, even if the image is many screens away. If that image is in a table or a collapsed section, Quick Look skips this step without picking a later image. Table images load only in visible cells.

Turning this setting off cancels pending requests and keeps images already displayed on the page. Closing the preview or switching files cancels requests for the previous preview.

**Switch Markdown previewers**

1. Close the Finder preview. Go to **System Settings → General → [Login Items & Extensions](https://support.apple.com/guide/mac-help/mtusr003/mac)** and find **Quick Look** under Extensions. On earlier macOS versions, search settings for Quick Look.
2. Enable only the Markdown previewer you want. For example, turn Glancy on and Markdown Preview off. Reverse the two switches to switch back. Leave extensions for other file types unchanged.
3. Select the file in Finder and press Space again. This leaves your default app for double-clicking unchanged.

This locally signed extension has yet to be verified on other Macs. Keep macOS security protections in place.

## If macOS blocks Glancy

**Stop if macOS reports damage, malware, possible harm to your computer or a device policy restriction.** Stop if the warning is unclear. Contact the maintainer or your device administrator. Keep system protections enabled. Do not approve individual components inside Glancy separately.

If the only issue is that Apple cannot verify the developer or check the app for malicious software, read [Apple’s safety guidance](https://support.apple.com/en-us/102445). Consider an exception only if you have verified the source and archive and accept the risk. After an attempted launch, look in System Settings → Privacy & Security for an **Open Anyway** (仍要打开) option specific to Glancy. Stop if it is missing. You can always cancel. The warning may return after an update or a reinstall of the same build.

## Update or reinstall

Check for Updates (检查更新) is currently unavailable. Quit Glancy with **⌘Q**, follow the first two [installation steps](#first-installation) for the new ZIP and extract it. Keep your existing records.

If you see two icons with the same name, select each in Finder and choose **Get Info**. Check **Where** and **Kind** to distinguish an app from an alias before removing anything. Drag the complete app into Applications. Choose **Replace** only after you identify the existing copy. Reopen Glancy from Applications. Under Settings → About (关于), check the version and the build number in parentheses.

## Troubleshooting

### Missing recent documents

Starting with build 4, File → Open Recent keeps its list across upgrades in the same Mac account. The first upgrade can import only entries macOS still provides. Press **⌘O** to reopen a missing entry. Selecting a confirmed missing local file silently removes that entry from the app menu. macOS manages the Dock separately.

Starting with build 7, if the ad hoc signature changes and recording is on, the first successful open also registers available local files from Open Recent with macOS. You don't need to reopen them individually. Network, cloud and temporarily unavailable entries stay in the app menu. To clear both lists, choose File → Open Recent → Clear Menu in Glancy.

### Reading positions

Check that the file path is unchanged. In Settings → Privacy (隐私), Remember Reading Position (记住阅读位置) is **off by default**. Once enabled, it starts recording the next time you scroll, turn a page or navigate. If Glancy cannot restore your place, you can keep reading. **Do not turn off Remember Reading Position or clear saved positions to troubleshoot.**

| Message | What to do |
| --- | --- |
| Clear incomplete (清除未完成) | **Retry (重试) repeats the deletion without asking again.** Read [Remove the app or clear history](#remove-the-app-or-clear-history) first. |
| Access to the key in your keychain was denied (未获准读取钥匙串中的阅读位置密钥) | Choose Request Access… (请求访问…) and confirm to request read access to the existing key only. macOS may ask for permission. You can cancel. You may need to authorize access again later. |
| Keychain locked (钥匙串已锁定) or Can’t read or write records (无法读写本机记录) | Unlock the keychain or check disk space and permissions, then choose Retry (重试). If you see Can’t turn on Remember Reading Position (无法开启位置记忆), Retry will try to turn on Remember Reading Position again. |
| Original key missing (未找到原密钥) | Glancy keeps your records and pauses saving and restoring positions. Choose Retry (重试) once the original key is available. Glancy cannot recover a lost key. The early test packages 0.1.0 (1) and 0.1.0 (2) shipped before Glancy added this safeguard. |

If there is no pending operation to enable the setting or clear saved positions, Retry checks local storage. When Remember Reading Position is on, it also tries to read the key without prompting. Once access returns, close the document window and reopen the original file to try restoring your place. The open window stays on its current page.

### A different app opens my documents

Installing Glancy may change which app opens Markdown files. To choose an app just once, Control-click the file in Finder and use **Open With**. To save that choice for a single file, use **Get Info → Open with**. Choose **Change All** only if you want the same default for that file type. The option in Glancy under Settings → General → Open With (设置… → 通用 → 用其他应用打开) affects only the choice inside Glancy. See [Apple’s instructions](https://support.apple.com/guide/mac-help/mh35597/mac).

### Code has no highlighting or diagrams and math show source

Check that you launched the complete app. Unsupported syntax stays readable as source. If several documents that worked before suddenly show the same problem, [report it](#report-a-problem). No separate runtime is needed.

## Remove the app or clear history

To remove the app only, quit with **⌘Q** and move Glancy from Applications to the Trash. Your original documents stay in place. Preferences, recent document entries, saved positions and keychain items may remain on the Mac. Reinstalling may retain settings and may restore only part of your history. See [Apple’s uninstall guide](https://support.apple.com/guide/mac-help/mh35835/mac).

To remove history as well, open Settings → Privacy (隐私) before uninstalling. You can handle each kind of record separately. **Clearing cannot be undone.**

- **Recent documents.** Record Recent Documents (记录最近打开的文档) is on by default. Turning it off stops new entries. Glancy stores up to ten paths in the account’s private `org.glancy.reader.recents` folder in Application Support, independently of reading positions and Keychain access. Clear Recent Documents and Clear Menu clear both Glancy’s local list and its system list. Your settings and reading positions stay in place.
- **Reading positions.** Clear Reading Positions… (清除阅读位置…) leaves the setting unchanged. To stop saving positions, turn off Remember Reading Position. If you have records, confirm Turn Off and Clear (关闭并清除). Clearing positions leaves recent documents and the Keychain key in place.

**If you see Clear incomplete (清除未完成), old records may remain.** Retry (重试) repeats the previous action, either Clear Reading Positions… (清除阅读位置…) or Turn Off and Clear (关闭并清除), without asking again. Choose it only if you still want to delete those records.

## Report a problem

In Settings → About (关于), select the version and build number and press **⌘C**. Choose Report an Issue (反馈问题) and confirm. If the app cannot launch, go to [GitHub Issues](https://github.com/jaxsyu/glancy/issues).

Include the version and build number or test archive filename, macOS version, whether you installed or updated, how to reproduce the problem, what you expected and what happened. Quote the warning with personal details removed. A small sample you made yourself can help.

**Issues are public.** Keep passwords, keys, personal paths, private documents, reading history, device identifiers, unredacted screenshots and full crash reports out of your report.
