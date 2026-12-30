namespace Glancy.Bench;

internal static partial class Program
{
    private static byte[] ReadTables(string path, out byte[] seats)
    {
        seats = Verified(Path.Combine(Path.GetDirectoryName(path)!, "图件 样本", "座位分布.png"), 38741,
            "0CDD943CFFDB5DB20623104C479692BFB2A1889EF9C20381C1F9B32D09C3890E");
        return Verified(path, 3799, "1A32AE57233DAD4AEA544C53DC030E65166B126D412557573C915A5A8DD0E65B");
    }

    private sealed partial class Series
    {
        internal void TableViews(byte[]? seats, bool full)
        {
            var file = Path.Combine(root, mode switch
            {
                "quotes-md" => "引用与分隔线.md",
                "colors-md" => "HTML 颜色.md",
                "architecture-md" => "Glancy_架构设计.md",
                "tables-md" when seats != null => "表格综合测试.md",
                _ => throw new InvalidDataException("Unknown layout sample.")
            });
            var directory = Path.Combine(root, "图件 样本");
            var picture = Path.Combine(directory, "座位分布.png");
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            if (seats != null)
            {
                Directory.CreateDirectory(directory);
                using var writer = new FileStream(picture, FileMode.CreateNew);
                writer.Write(seats);
            }
            using var reader = Start(file, out _);
            int pid = reader.Id, width = 920;
            log($"tables pid={pid} sample={Path.GetFileName(file)}");
            var window = WaitForWindow(reader, file, 0, out _);
            try
            {
                Thread.Sleep(1350);
                if (mode is "quotes-md" or "colors-md") InspectDetails(mode == "quotes-md");
                else if (seats == null) InspectArchitecture();
                else InspectTables();
                Guard();
            }
            catch
            {
                FailedMeasurement(window, reader, file);
                throw;
            }
            Desktop.Close(window, reader);
            Verify(file, input);
            if (seats != null)
            {
                Verify(picture, seats);
                File.Delete(picture);
                Directory.Delete(directory);
            }
            File.Delete(file);
            log("exit=0 sampleUnchanged=True" + (seats == null ? "" : " pictureUnchanged=True"));

            void InspectDetails(bool quotes)
            {
                if (quotes) Hover(289);
                Shot("01-start");
                Key(Keys.ControlKey, Keys.End);
                Shot("02-end");
                if (quotes)
                {
                    Hover(671);
                    // Include the default tooltip delay before capturing
                    // its overlap with the soon-to-open find field.
                    Thread.Sleep(1450);
                    Shot("02-hover");
                }
                Hit(quotes ? "从出站口往东走" : "Midnight", "03-match");
                if (quotes) Hover(289);
                Key(Keys.Escape);
                Shot("04-dismiss");
                Key(Keys.ControlKey, Keys.Home);
                Shot("05-return");
                if (!full) return;
                Adjust();
                Shot("06-layout");
                Key(Keys.Escape);
                Shot("07-light");
                Press(671, 26);
                Press(623, 124);
                Key(Keys.Escape);
                Resize(580, "08-dark");
                Resize(360, "09-narrow");
                Key(Keys.PageDown);
                Shot("10-next");
                Hit(quotes ? "愿每一个清晨" : "Stone", "11-narrow-match");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Resize(920, "12-dark-return");
                Press(671, 26);
                Press(482, 125);
                Press(680, 75);
                Shot("13-reset");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Shot("14-again");
            }

            void InspectArchitecture()
            {
                Hit("MarkdownReader.swift", "01-default");
                Hit("Glancy/Probe.swift", "02-default-last");
                Key(Keys.Escape);
                if (!full) return;
                Adjust();
                Shot("03-layout");
                Key(Keys.Escape);
                Hit("MarkdownReader.swift", "04-reader");
                Hit("BlockAttachment.swift", "05-attachment");
                Hit("MarkdownStyle.swift", "06-style");
                Hit("Glancy/Probe.swift", "07-last");
                Hit("普通 Release 继续排除试验能力", "08-last-end");
                Key(Keys.Escape);
                Shot("09-uncovered");
                Press(671, 26);
                Press(680, 75);
                Shot("10-reset");
                Key(Keys.Escape);
            }

            void Adjust()
            {
                // Use the reader's own size control and numeric width field.
                Press(671, 26);
                Press(574, 262);
                Press(702, 356);
                Key(Keys.ControlKey, Keys.A);
                Desktop.Type(window, pid, "630");
                Key(Keys.Enter);
            }

            void InspectTables()
            {
                Shot("01-index");
                Key(Keys.PageDown);
                Shot("02-details");
                Hit("BAY-321", "03-pinned");
                Resize(580, "04-pinned");
                Resize(460, "05-unpinned");
                Resize(360, "06-left-fade");
                Hit("西岸联络站", "07-right-fade");
                Resize(920, "08-return");
                Key(Keys.Escape);
                if (full)
                {
                    Hit("先在舱口", "09-images");
                    Hit("S-208", "10-colours");
                    Hit("礁石旁", "11-breaks");
                    Key(Keys.Escape);
                    Key(Keys.ControlKey, Keys.Home);
                    Adjust();
                    Shot("12-layout");
                    Key(Keys.Escape);
                    Shot("13-index-16");
                    Hit("BAY-321", "14-pin-16");
                    Key(Keys.Escape);
                    Press(671, 26);
                    Press(623, 124);
                    Key(Keys.Escape);
                    Resize(580, "15-dark");
                    Hit("S-208", "16-colours-dark");
                    Key(Keys.Escape);
                    Resize(920, "17-dark-return");
                    Press(671, 26);
                    Press(482, 125);
                    Press(680, 75);
                    Shot("18-default");
                    Key(Keys.Escape);
                }
                Key(Keys.ControlKey, Keys.Home);
                Shot("19-index-again");
            }

            void Guard() => Desktop.Check(window, pid, Path.GetFileName(file), new Size(width, 710));

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(320);
                Guard();
            }

            void Hover(int x)
            {
                Guard();
                Desktop.Hover(window, pid, new Size(920, 710), new Point(x, 26));
            }

            void Press(int x, int y)
            {
                Guard();
                Desktop.Press(window, pid, new Size(920, 710), new Point(x, y));
                Thread.Sleep(390);
                Guard();
            }

            void Shot(string label)
            {
                Thread.Sleep(400);
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, label + ".png"));
                log($"phase={label} width={width}");
            }

            void Resize(int next, string label)
            {
                Guard();
                Desktop.Resize(window, pid, width = next);
                Thread.Sleep(360);
                Shot(label);
            }

            void Hit(string text, string label)
            {
                Key(Keys.ControlKey, Keys.F);
                Key(Keys.ControlKey, Keys.A);
                var main = new WatchedWindow(window, pid, Path.GetFileName(file), new Size(width, 710));
                main.RequireFocus("在文档中查找");
                PrepareQueryClipboard(main, pid);
                var typed = text.ToLowerInvariant();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Desktop.Type(window, pid, typed);
                if (mode == "architecture-md")
                {
                    // Each full query occurs exactly once. A short prefix
                    // can also match; wait for both facts before capture.
                    main.WaitForQuery(typed, 6000);
                    long editor = clock.ElapsedMilliseconds;
                    main.WaitForText("1 / 1", 6000);
                    log($"query={label} editorObservedMs={editor} countObservedMs={clock.ElapsedMilliseconds}");
                }
                else Thread.Sleep(620);
                Shot(label);
                Guard();
                CopyQueryHit(main, pid, text);
                log($"external={text}");
            }
        }
    }
}
