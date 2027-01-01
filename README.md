<p align="center">
  <img src="./apps/macos/Resources/Glancy-White.png" alt="" width="128" height="128">
</p>

<h1 align="center">Glancy</h1>

English · [简体中文](README.zh-CN.md) · [Changelog](CHANGELOG.md) · [Build from source](#build-from-source) · [MIT License](LICENSE)

**Glancy is a free, open-source Markdown and PDF reader for Mac.**

Open a Markdown document, follow a link to a PDF, and come back to the paragraph you were reading. Glancy keeps each document in its own window. It opens local files directly and leaves the originals untouched.

> **In development.** There is no public download yet. If the maintainer sent you a test build, see the [installation and update guide](docs/macos-install.en.md).

**Interface language.** Glancy follows the macOS language for this app by default and uses English if no supported language matches. Press **⌘,** and go to **Glancy → Settings… → General → Language** (设置… → 通用 → 语言). Choose **English**, **简体中文** or **System Default**. Glancy saves and applies the choice immediately in open windows. Document text, filenames and paths stay unchanged.

## Read a report alongside its sources

1. Open a Markdown file with **⌘O** or drop it onto a Glancy window.
2. Follow a link to a local PDF. Enter a page number or press **⌘F** to look up a quoted amount.
3. Switch back to the Markdown window. Your place and search are still there.

Glancy is read-only. When you save changes in another app, Glancy reloads the file and tries to keep your place. If the reload fails, you can keep reading the previous version.

## What you can read

- **Quick Look.** Select a downloaded `.md` or `.markdown` file in Finder and press Space to see formatted tables, syntax highlighting, diagrams and math. The extension uses read-only access for local images referenced by relative paths, including images in a sibling folder. Like the reader, Quick Look prioritizes visible and nearby public HTTPS images. It can also start loading the first remote image when you open the preview, even if it is many screens away. The preview explains unavailable images in place. Previewing saves no history or reading position. [Quick Look setup](docs/macos-install.en.md#preview-markdown-in-finder)
- **Markdown.** Navigate by heading, search across the document, and copy text or tables. Wide tables and long lines of code scroll inside their own blocks.
- **Code, diagrams and math.** Read syntax-highlighted code, 11 kinds of Mermaid diagrams and common TeX expressions offline. Switch back to the source when you need it.
- **HTML inside Markdown.** Read supported text, images, tables and expandable sections. Glancy does not run scripts from your documents.
- **PDF.** Follow bookmarks, jump to a page and choose fit-to-width, fit-to-page or manual zoom. Text search requires a text layer. You can read scanned pages, but Glancy does not perform OCR.

Glancy respects PDF copying restrictions. It can show simple text fields and PDFs that only request the first page, without running actions. If a file needs a password or a form cannot be displayed faithfully, Glancy explains why and offers to open it in another app.

## Privacy and reading history

You can read local documents offline. Glancy does not upload your documents, file paths or reading history. **Remote images load by default in both the reader and Finder previews.** Image hosts may see your IP address and access time before you scroll to an image. To prevent these requests, turn off **Automatically Load Remote Images** in **Glancy → Settings… → Privacy** before opening or previewing a document. Turning this off cancels pending requests. Closing a preview or switching files cancels requests for the previous preview.

Glancy uses two independent settings for history.

| Setting | Default | What it does |
| --- | --- | --- |
| Record Recent Documents | On | Keeps up to ten paths in a private local folder across upgrades and registers opened files with macOS. After an ad hoc signature change, the first successful open also restores available local entries to the system list. Turning it off stops new entries. File → Open Recent → Remove from Glancy List keeps the file, reading position and Dock entry. Clearing recent documents clears both Glancy lists. Retry failed changes in the menu or Settings → Privacy. |
| Remember Reading Position | Off | Saves your place locally after you scroll, navigate or turn a page. Reopen the same file at the same path to resume. Turning this off asks for confirmation before deleting any saved positions. |

If Glancy stops restoring your place after an update, leave the setting on and follow the [recovery steps](docs/macos-install.en.md#reading-positions). Avoid clearing your saved positions while troubleshooting.

## Build from source

Current testing focuses on Macs with Apple silicon. The deployment target is macOS 13.0. The minimum supported version has not yet been verified on hardware.

Install the Apple Command Line Tools or Xcode. From the repository root, run the following commands.

```sh
cd apps/macos
./Scripts/build.sh
.build/release/Checks
```

The first build fetches pinned revisions of Swift Markdown, swift-cmark and SwiftMath from GitHub. Subsequent builds can work offline when those sources are cached. The build uses Swift, AppKit, TextKit and PDFKit. Only the regular app includes the Markdown Quick Look extension. The syntax highlighting, diagram and math helpers ship inside the app. No Node.js installation is required.

Keep fixtures out of your daily account’s recent documents. Use the isolated Bench driver for samples and a separate test account for regular app, Dock and external handoff tests. To launch the regular app without a document, run `open "$PWD/out/Glancy.app"` from the same directory. To check both the regular and instrumented builds, run these commands in order.

```sh
./Scripts/build.sh --bench
./Scripts/check_release.sh
```

For a clean build, use `./Scripts/build.sh --clean`. The [Chinese engineering guide](README.zh-CN.md#构建和阅读) covers build options, [testing and performance](README.zh-CN.md#本地分级验证) and [packaging](README.zh-CN.md#内部-zip-封装与回验).

## Project status and feedback

See the [unreleased changes](CHANGELOG.md), [known limitations](docs/TECH_DEBT.md) and [CI runs](https://github.com/jaxsyu/glancy/actions/workflows/ci.yml). The [requirements](docs/prd/README.md), [architecture](docs/Glancy_架构设计.md) and [design notes](docs/design/README.md) are currently in Chinese.

[Report an issue](https://github.com/jaxsyu/glancy/issues) with the Glancy version and build number, macOS version, steps to reproduce, and what you expected and observed. Issues are public. Use a small example you made yourself and [remove private details](docs/macos-install.en.md#report-a-problem).

## License

Glancy’s own code is available under the [MIT License](LICENSE). Third-party components and assets retain their own terms. Licensing for the Glancy logo and character artwork is still undecided.

Copyright (c) 2026 Yu (jaxsyu)

| Component | License and scope | Files in the macOS app |
| --- | --- | --- |
| Glancy | MIT for Glancy’s own code | `Glancy-LICENSE.txt` |
| [Swift Markdown 0.3.0](https://github.com/swiftlang/swift-markdown/tree/e4f95e2dc23097a1a9a1dfdfe3fe3ee44de77378) | Apache 2.0 with the Runtime Library Exception and upstream notices | `LICENSE.txt`, `NOTICE.txt` |
| [swift-cmark 0.3.0](https://github.com/swiftlang/swift-cmark/blob/f218e5d7691f78b55bfa39b367763f4612486c35/COPYING) | BSD, MIT and other terms for individual sources | `COPYING` |
| [Prism 1.30.0](apps/macos/ThirdParty/Prism/README.md) | MIT for the bundled components | `Prism-LICENSE.txt` |
| [Mermaid 13.0.0](apps/macos/ThirdParty/Mermaid/README.md) | MIT for 11 diagram modules, core, mermaid-base and shared, with notices for Braintree and mermaid-ascii | `Mermaid-LICENSE.txt` |
| [SwiftMath 1.8.1 and Latin Modern Math 1.959](apps/macos/ThirdParty/SwiftMath/README.md) | MIT notices for SwiftMath and MathChat, GUST Font License for the font | `SwiftMath-LICENSE.txt` |

Read or copy all seven notices offline in **Glancy → Settings… → About → Open Source Notices**. The build copies the root `LICENSE` into `Contents/Resources/Glancy-LICENSE.txt` unchanged. The release check compares the bundled notices with their sources.

The [prototype icon notices](docs/design/prototype/THIRD-PARTY-NOTICES.txt) cover Lucide (ISC) and icons derived from Feather (MIT). The prototype, its icon notices and the [test samples](docs/design/README.md) stay outside the app. Third-party sample materials retain their original terms.
