import AppKit

extension AppDelegate {
    enum MemoryAction { case enable, disable, clear }

    func observeMemory() {
        Task {
            await HistoryWrites.store.observe { [weak self] status in
                DispatchQueue.main.async { [weak self] in
                    guard let self else { return }
                    let initial = HistoryWrites.status == nil
                    HistoryWrites.status = status
                    self.remember.state = status.enabled == true ? .on : .off
                    self.setMemoryBusy(initial ? false : self.memoryBusy)
                }
            }
        }
    }

    func retryMemory(_ access: ReadingHistoryKey.Access = .silent) {
        guard !memoryBusy else { return }
        if access == .requestExisting {
            guard failedMemoryAction == nil, HistoryWrites.status?.canRequestAccess == true else { return }
        }
        if let failedMemoryAction { changeMemory(failedMemoryAction); return }
        guard HistoryWrites.status?.unavailable == true else { return }
        setMemoryBusy(true)
        // Discard completed nil ticket tasks in every window. No late restore
        // or save until the next open or deliberate movement.
        invalidateHistory()
        // Wait for earlier writes, but never make quitting wait for a user
        // responding to the system Keychain dialog. Saves are already paused.
        Task.detached { [last = HistoryWrites.last] in
            await last?.value
            await HistoryWrites.store.retry(access)
            DispatchQueue.main.async { self.setMemoryBusy(false) }
        }
    }

    @objc func toggleMemory() {
        guard remember.isEnabled else { return }
        if let failedMemoryAction { showMemoryError(failedMemoryAction); return }
        if remember.state != .on { changeMemory(.enable); return }

        // Check queued samples as well as SQLite, in the same order as saves.
        // Only an empty store may be disabled without a destructive confirmation.
        let owner = alertWindow
        let withoutWindow = owner == nil
        setMemoryBusy(true)
        HistoryWrites.submit { [weak owner] store in
            let result = await store.disableIfEmpty()
            DispatchQueue.main.async { [weak owner] in
                if let result {
                    self.invalidateHistory()
                    self.finishMemory(.disable, success: result)
                } else {
                    self.setMemoryBusy(false)
                    if (withoutWindow || owner != nil) && owner === self.alertWindow {
                        self.askToClear(.disable)
                    }
                }
            }
        }
    }

    @objc func confirmClear() {
        guard clearMemory.isEnabled else { return }
        if let failedMemoryAction, failedMemoryAction != .clear { showMemoryError(failedMemoryAction); return }
        askToClear(.clear)
    }

    private var alertWindow: NSWindow? {
        NSApp.keyWindow ?? NSApp.orderedWindows.first(where: { $0.isVisible && $0.canBecomeKey }) ?? emptyWindow
    }

    private func askToClear(_ action: MemoryAction) {
        let off = action == .disable
        let alert = NSAlert()
        alert.icon = GlancyMark.image()
        alert.messageText = off ? "关闭位置记忆并清除记录？" : "清除所有阅读位置？"
        alert.informativeText = off
            ? "将删除这台 Mac 上保存的所有阅读位置，并停止保存新位置。当前文档和最近文档菜单保持不变。"
            : "将删除这台 Mac 上保存的所有阅读位置。当前视口、记忆开关和最近文档菜单保持不变。此操作无法撤销。"
        alert.addButton(withTitle: "取消").keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: off ? "关闭并清除" : "清除记录").hasDestructiveAction = true
        let decide: (NSApplication.ModalResponse) -> Void = { [weak self] response in
            if response == .alertSecondButtonReturn { self?.changeMemory(action) }
            else { self?.settings?.refreshPrivacy() }
        }
        if let window = alertWindow {
            alert.beginSheetModal(for: window, completionHandler: decide)
        } else { decide(alert.runModal()) }
    }

    private func setMemoryBusy(_ busy: Bool) {
        memoryBusy = busy
        let ready = !busy && HistoryWrites.status?.enabled != nil
        remember.isEnabled = ready
        clearMemory.isEnabled = ready
        settings?.refreshPrivacy()
    }

    private func invalidateHistory() {
        for reader in readers.values { reader.session.history.forget() }
    }

    func changeMemory(_ action: MemoryAction) {
        guard clearMemory.isEnabled else { return }
        setMemoryBusy(true)
        invalidateHistory()
        HistoryWrites.submit { store in
            let success: Bool
            if action == .clear { success = await store.clear() }
            else { success = await store.setEnabled(action == .enable) }
            DispatchQueue.main.async { self.finishMemory(action, success: success) }
        }
    }

    private func finishMemory(_ action: MemoryAction, success: Bool) {
        failedMemoryAction = success ? nil : action
        setMemoryBusy(false)
        if success {
            settings?.memoryChanged(action)
            return
        }
        if settings?.showingPrivacy != true { showMemoryError(action) }
    }

    private func showMemoryError(_ action: MemoryAction) {
        let alert = NSAlert()
        alert.icon = GlancyMark.image()
        alert.messageText = action == .enable ? "无法开启阅读位置记忆" : "未能清除阅读位置"
        alert.informativeText = "保存和恢复阅读位置已暂停。旧记录可能仍在本机。请检查磁盘空间和访问权限后重试。"
        alert.addButton(withTitle: "稍后").keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: "重试")
        let decide: (NSApplication.ModalResponse) -> Void = { [weak self] response in
            if response == .alertSecondButtonReturn { self?.changeMemory(action) }
        }
        if let window = alertWindow { alert.beginSheetModal(for: window, completionHandler: decide) }
        else { decide(alert.runModal()) }
    }
}
