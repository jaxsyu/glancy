namespace Glancy.View;

// Translate only Glancy's fixed status messages. Keep file names and content
// separate, including on an already-visible batch report after a language change.
internal readonly record struct OpenProblem(string Name, string Reason, int Rejected = 0)
{
    internal string Display(bool english) => Rejected > 0
        ? english ? $"{Rejected} input(s) had no usable local path." : $"{Rejected} 份文件没有可用的本地绝对路径。"
        : Name + "　" + InterfaceText.Message(Reason, english);
}

internal static class InterfaceText
{
    internal static bool English(LanguageChoice language, string culture)
    {
        if (language != LanguageChoice.System)
            return language == LanguageChoice.English;
        var name = culture.ToLowerInvariant();
        return name is not ("zh" or "zh-hans" or "zh-cn" or "zh-sg") &&
            !name.StartsWith("zh-hans-", StringComparison.Ordinal) &&
            !name.StartsWith("zh-cn-", StringComparison.Ordinal) &&
            !name.StartsWith("zh-sg-", StringComparison.Ordinal);
    }

    internal static string Message(string original, bool english) => !english ? original : original switch
    {
        "请选择 Markdown 文件。" => "Choose a Markdown file.",
        "不能打开网络共享上的文件。" => "Network shares are not supported.",
        "只能读取已经下载到本机的普通文件。" => "Choose a regular file already downloaded to this computer.",
        "无法按 UTF-8 读取这份文件。" => "This file is not valid UTF-8.",
        "找不到这份文件。" => "File not found.",
        "这不是一份文件。" => "Choose a file.",
        "没有读取这份文件的权限。" => "You do not have permission to read this file.",
        "无法打开这份文件。" => "Could not open this file.",
        "无法解析这份 Markdown。" => "Could not parse this Markdown document.",
        "这份文件是空的。" => "This file is empty.",
        "文件正在更新，请稍后重试。" => "The file is changing. Try again shortly.",
        "不支持此格式" => "Unsupported format",
        "请拖入本地文档。" => "Drop a local document here.",
        "偏好暂时无法保存，原有设置已保留。" => "Could not save preferences. Previous settings were kept.",
        "自动更新已暂停。请按 F5 重新读取。" => "Live updates paused. Press F5 to reload.",
        "新版暂时为空，仍显示原来的内容。" => "The new version is empty. The previous version is still displayed.",
        "已回到上次阅读位置附近。" => "Returned near your last reading position.",
        "未能复制，请重试。" => "Could not copy. Try again.",
        _ => original,
    };
}
