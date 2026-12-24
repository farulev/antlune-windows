using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace TerhonNative
{
    public class FilePreview : Grid
    {
        const int EditLimit = 2 * 1024 * 1024, SampleLimit = 64 * 1024;
        const string Muted = "#9CAAB9", Accent = "#7ADDC1";
        readonly TextBlock title = Ui.Text("", 15, "#F2F5F7");
        readonly TextBlock info = Ui.Text("", 12, Muted);
        readonly TextBlock status = Ui.Text("", 12, Muted);
        readonly Grid body = new Grid();
        readonly WrapPanel tools = new WrapPanel();
        readonly TextBox editor = new TextBox();
        readonly Button save, copy, previous, next, restore, ask, external, full;
        readonly Stack<int> pages = new Stack<int>();
        int generation, offset, nextOffset;
        bool editable, textFile, shellDocument, updating;
        string original = "", originalView = "", metadata = "";
        Encoding encoding;
        byte[] source;
        Task<bool> saving;

        public string CurrentPath { get; private set; }
        public bool IsDirty { get; private set; }
        public event Action<string> Notice;
        public event Action<string> AskAI;
        public event Action Saved;

        public FilePreview()
        {
            Background = Ui.B("#111519");
            ClipToBounds = true;
            for (int i = 0; i < 4; i++)
                RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(14, 11, 14, 5) };
            title.FontWeight = FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            info.Margin = new Thickness(0, 4, 0, 2);
            header.Children.Add(title);
            header.Children.Add(info);
            Children.Add(header);
            tools.Margin = new Thickness(9, 0, 9, 7);
            SetRow(tools, 1); Children.Add(tools);
            SetRow(body, 2); Children.Add(body);
            status.Margin = new Thickness(14, 7, 14, 9);
            status.TextWrapping = TextWrapping.Wrap;
            SetRow(status, 3); Children.Add(status);
            save = Tool("Сохранить", async delegate { await SaveAsync(); });
            save.ToolTip = "Ctrl+S";
            save.Background = Ui.B("#203D37");
            save.Foreground = Ui.B(Accent);
            copy = Tool("Сохранить копию", async delegate { await SaveCopy(); });
            restore = Tool("Вернуть версию", async delegate { await RestoreAsync(); });
            restore.ToolTip = "Загрузить предыдущую сохранённую версию в редактор";
            previous = Tool("‹ Назад", async delegate { await ShowPage(false); });
            next = Tool("Далее ›", async delegate { await ShowPage(true); });
            ask = Tool("Спросить AI", async delegate {
                if (await SaveAsync() && !String.IsNullOrEmpty(CurrentPath) && AskAI != null) AskAI(CurrentPath);
            });
            external = Tool("Открыть в Windows", async delegate { if (await SaveAsync()) Launch(); });
            full = Tool("Загрузить целиком", async delegate { await OpenAsync(CurrentPath,true); });
            editor.AcceptsReturn = true;
            editor.AcceptsTab = true;
            editor.TextWrapping = TextWrapping.NoWrap;
            editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            editor.VerticalContentAlignment = VerticalAlignment.Top;
            editor.FontSize = 14;
            editor.Background = Ui.B("#111519");
            editor.Foreground = Ui.B("#F2F5F7");
            editor.CaretBrush = Ui.B(Accent);
            editor.Padding = new Thickness(12);
            editor.BorderBrush = Ui.B("#27303B");
            editor.BorderThickness = new Thickness(0, 1, 0, 1);
            editor.TextChanged += delegate {
                if (!updating && editable) {
                    IsDirty = editor.Text != originalView;
                    UpdateEditor();
                }
            };
            PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && editable) {
                    e.Handled = true;
                    await SaveAsync();
                }
            };
            Reset(null);
        }

        Button Tool(string name, RoutedEventHandler action)
        {
            var button = Ui.Btn(name, action);
            button.Margin = new Thickness(3);
            button.Padding = new Thickness(10, 5, 10, 5);
            tools.Children.Add(button);
            return button;
        }

        static Visibility Show(bool value) { return value ? Visibility.Visible : Visibility.Collapsed; }
        void Message(string message, bool error = false)
        {
            status.Text = message;
            status.Foreground = Ui.B(error ? "#FFAA95" : Muted);
            if (error && Notice != null) Notice(message);
        }
        void Center(string text)
        {
            body.Children.Clear();
            var label = Ui.Text(text, 14, Muted);
            label.TextWrapping = TextWrapping.Wrap;
            label.TextAlignment = TextAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(24);
            body.Children.Add(label);
        }
        void Fill(string text)
        {
            updating = true;
            editor.IsUndoEnabled = false;
            editor.Text = text;
            editor.IsUndoEnabled = editable;
            editor.IsReadOnly = !editable;
            editor.CaretIndex = 0;
            editor.ScrollToHome();
            originalView = editor.Text;
            updating = false;
        }
        void Reset(string path)
        {
            CurrentPath = path;
            editable = IsDirty = textFile = shellDocument = false;
            source = null; original = metadata = ""; encoding = null;
            offset = 0; nextOffset = -1; pages.Clear();
            Fill("");
            title.Text = path == null ? "Просмотр файла" : Path.GetFileName(path);
            info.Foreground = Ui.B(Muted);
            title.ToolTip = path;
            info.Text = "";
            Message("");
            foreach (Button b in tools.Children) b.Visibility = Visibility.Collapsed;
            tools.IsEnabled = true;
            Center(path == null ? "Выберите файл для просмотра или редактирования." : "Открываю файл…");
        }

        public async void Clear()
        {
            int id = ++generation;
            if (await SaveAsync() && id == generation) Reset(null);
        }

        static bool In(string ext, string group)
        {
            return ext.Length > 0 && group.Split(' ').Contains(ext);
        }

        public async Task OpenAsync(string path, bool loadFull=false)
        {
            if (String.IsNullOrWhiteSpace(path)) { Clear(); return; }
            int id = ++generation;
            if (!await SaveAsync() || id != generation) return;
            try {
                path = Path.GetFullPath(path);
                Reset(path);
                string ext = Path.GetExtension(path).ToLowerInvariant();
                bool doc = In(ext, ".pdf .docx .pptx .xlsx");
                bool image = In(ext, ".png .jpg .jpeg .bmp .gif .tif .tiff .ico .webp .heic .avif");
                shellDocument = doc || image;
                long size = await Task.Run(() => new FileInfo(path).Length);
                if (id != generation) return;
                external.Visibility = ask.Visibility = Visibility.Visible;
                external.Content = shellDocument ? "Открыть в Windows" : "Показать в папке";
                metadata = Size(size);
                info.Text = metadata;
                if (doc) {
                    await DocumentPage(id, path, 0);
                } else if (image) {
                    var picture = await Task.Run(() => LoadImage(path));
                    if (id != generation) return;
                    body.Children.Clear();
                    body.Children.Add(new Image { Source = picture, Stretch = Stretch.Uniform, Margin = new Thickness(8) });
                    Message("Предпросмотр изображения");
                } else {
                    var data = await Task.Run(() => Read(path,loadFull));
                    if(id==generation)full.Visibility=Show(data.Partial);
                    if (id != generation) return;
                    textFile = true;
                    external.Content = "В Блокноте";
                    source = data.Bytes; encoding = data.Codec; original = data.Text;
                    editable = !data.Partial && !data.ReadOnly;
                    editor.FontFamily = new FontFamily("Consolas");
                    editor.TextWrapping = TextWrapping.NoWrap;
                    Fill(original);
                    body.Children.Clear();
                    body.Children.Add(editor);
                    if (editable) UpdateEditor();
                    else {
                        info.Text = metadata + "  ·  " + EncodingName(encoding);
                        Message(data.Partial ? "Показано начало. Для редактирования загрузите файл целиком." : "Только чтение");
                    }
                }
            } catch (Exception ex) {
                if (id != generation) return;
                Center("Предпросмотр недоступен.");
                Message(ex.Message, true);
            }
        }

        async Task DocumentPage(int id, string path, int position)
        {
            var result = await Bridge.FileOp("pc_read", new { path = path, offset = position });
            if (id != generation) return;
            string error = Bridge.Str(result, "error");
            if (!String.IsNullOrEmpty(error)) throw new IOException(error);
            string text = Bridge.Str(result, "text");
            object more = Bridge.Get(result, "next_offset");
            int following = more == null ? -1 : Convert.ToInt32(more);
            if (position > offset) pages.Push(offset);
            if (position < offset && pages.Count > 0) pages.Pop();
            offset = position; nextOffset = following;
            editor.FontFamily = new FontFamily("Segoe UI");
            editor.TextWrapping = TextWrapping.Wrap;
            Fill(text);
            body.Children.Clear(); body.Children.Add(editor);
            previous.Visibility = Show(pages.Count > 0);
            next.Visibility = Show(nextOffset > offset);
            Message("Текст документа  ·  Часть " + (pages.Count + 1) + "  ·  Только чтение");
        }

        async Task ShowPage(bool forward)
        {
            int id = generation;
            tools.IsEnabled = false;
            try { await DocumentPage(id, CurrentPath, forward ? nextOffset : pages.Peek()); }
            catch (Exception ex) { if (id == generation) Message(ex.Message, true); }
            finally { if (id == generation) tools.IsEnabled = true; }
        }

        void Launch()
        {
            if (String.IsNullOrEmpty(CurrentPath)) return;
            try {
                string quoted = "\"" + CurrentPath + "\"";
                if (shellDocument) Process.Start(new ProcessStartInfo(CurrentPath) { UseShellExecute = true, Verb = "open" });
                else {
                    string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                        textFile ? @"System32\notepad.exe" : "explorer.exe");
                    Process.Start(exe, textFile ? quoted : "/select," + quoted);
                }
            } catch (Exception ex) { Message(ex.Message, true); }
        }

        static BitmapImage LoadImage(string path)
        {
            using (var stream = File.OpenRead(path)) {
                if (stream.Length > 64L * 1024 * 1024) throw new IOException("Откройте большое изображение в Windows.");
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                int w = frame.PixelWidth, h = frame.PixelHeight;
                if ((long)w * h > 200000000) throw new IOException("Откройте большое изображение в Windows.");
                stream.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (w >= h && w > 3200) image.DecodePixelWidth = 3200;
                if (h > w && h > 3200) image.DecodePixelHeight = 3200;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        class Data
        {
            public Encoding Codec;
            public byte[] Bytes;
            public string Text;
            public bool Partial, ReadOnly;
        }
        static string Size(long bytes)
        {
            return bytes < 1024 ? bytes + " Б" : bytes < 1048576 ?
                (bytes / 1024.0).ToString("0.#") + " КБ" : (bytes / 1048576.0).ToString("0.#") + " МБ";
        }
        static string EncodingName(Encoding codec)
        {
            return codec.WebName.ToUpperInvariant() + (codec.GetPreamble().Length > 0 ? " BOM" : "");
        }
        static Data Read(string path,bool loadFull)
        {
            var flags = File.GetAttributes(path);
            using (var stream = File.OpenRead(path)) {
                bool partial = !loadFull && stream.Length > EditLimit;
                byte[] bytes = new BinaryReader(stream).ReadBytes(partial ? SampleLimit : checked((int)stream.Length));
                var data = Decode(bytes, partial, loadFull);
                data.ReadOnly = (flags & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0;
                return data;
            }
        }
        static Data Decode(byte[] b, bool partial, bool loadFull=false)
        {
            bool le = b.Length >= 2 && b[0] == 255 && b[1] == 254;
            bool be = b.Length >= 2 && b[0] == 254 && b[1] == 255;
            bool utf8Bom = b.Length >= 3 && b[0] == 239 && b[1] == 187 && b[2] == 191;
            Encoding codec = new UTF8Encoding(utf8Bom, true);
            if (le || be) codec = new UnicodeEncoding(be, true, true);
            else if (!utf8Bom && b.Length >= 2 && b.Length % 2 == 0) {
                int pairs = Math.Min(2048, b.Length / 2), even = 0, odd = 0;
                for (int i = 0; i < pairs; i++) {
                    if (b[i*2] <= 5) even++;
                    if (b[i*2+1] <= 5) odd++;
                }
                if (Math.Max(even, odd) >= pairs * .85 && Math.Min(even, odd) < pairs * .3)
                    codec = new UnicodeEncoding(even > odd, false, true);
            }
            int start = codec.GetPreamble().Length;
            string text;
            try {
                char[] chars = new char[codec.GetMaxCharCount(b.Length)];
                int count = codec.GetDecoder().GetChars(b, start, b.Length - start, chars, 0, !partial);
                text = new string(chars, 0, count);
            } catch (DecoderFallbackException) {
                if (codec.CodePage != 65001 || utf8Bom) throw;
                codec = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                text = codec.GetString(b);
            }
            if (text.Any(c => c == '\0' || (c < 32 && !Char.IsWhiteSpace(c)))) throw new IOException("Двоичный файл");
            if (!loadFull && text.Length > SampleLimit && !text.Substring(0, SampleLimit).Contains("\n")) {
                partial = true; text = text.Substring(0, SampleLimit);
            }
            return new Data { Codec = codec, Text = text, Bytes = b, Partial = partial };
        }

        static string Lines(string input, string originalText)
        {
            string normal = input.Replace("\r\n", "\n").Replace('\r', '\n');
            if (!originalText.Contains("\r")) return originalText.Contains("\n") ? normal : normal.Replace("\n", "\r\n");
            string old = originalText.Replace("\r\n", "");
            if (!old.Contains("\r") && !old.Contains("\n")) return normal.Replace("\n", "\r\n");
            var endings = new Queue<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(originalText, @"\r\n|\r|\n"))
                endings.Enqueue(m.Value);
            string first = endings.Peek();
            return System.Text.RegularExpressions.Regex.Replace(normal, "\n", delegate {
                return endings.Count > 0 ? endings.Dequeue() : first;
            });
        }

        static string BackupPath(string path)
        {
            using (var sha = SHA256.Create()) {
                string key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace("-", "");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Terhon", "Native", "Backups", key + ".dpapi");
            }
        }

        static byte[] Encode(Encoding codec, string text)
        {
            try { return codec.GetPreamble().Concat(codec.GetBytes(text)).ToArray(); }
            catch (EncoderFallbackException) {
                throw new IOException("Новые символы не поддерживаются исходной кодировкой. Сохраните копию в UTF-8.");
            }
        }
        static void Replace(string path, byte[] expected, byte[] bytes)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(path), ".terhon-" + Guid.NewGuid().ToString("N") + ".tmp");
            string backup = BackupPath(path);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) {
                if (file.Length != expected.Length || !new BinaryReader(file).ReadBytes(expected.Length).SequenceEqual(expected))
                    throw new IOException("Файл изменился на диске. Сохраните правки в отдельную копию.");
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.WriteAllBytes(backup, ProtectedData.Protect(expected, null, DataProtectionScope.CurrentUser));
                bool staged = false;
                try {
                    using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        staged = true;
                        output.Write(bytes, 0, bytes.Length); output.Flush(true);
                    }
                    File.Replace(tmp, path, null);
                    staged = false;
                } finally { if (staged) File.Delete(tmp); }
            }
        }

        void UpdateEditor()
        {
            info.Foreground = Ui.B(IsDirty ? Accent : Muted);
            info.Text = metadata + "  ·  " + EncodingName(encoding) + (IsDirty ? "  ·  Изменён" : "");
            save.Visibility = Visibility.Visible;
            save.IsEnabled = IsDirty;
            restore.Visibility = Show(!IsDirty && File.Exists(BackupPath(CurrentPath)));
            copy.Visibility = Show(IsDirty);
            Message("Ctrl+S  ·  Автосохранение при переходе");
        }

        public async Task<bool> SaveAsync()
        {
            if (saving != null) return await saving;
            if (!IsDirty || !editable) return true;
            saving = WriteAsync();
            try { return await saving; }
            finally { saving = null; }
        }

        async Task<bool> WriteAsync()
        {
            editor.IsReadOnly = true;
            tools.IsEnabled = false;
            try {
                string input = editor.Text, path = CurrentPath;
                Message("Сохраняю файл…");
                var stored = await Task.Run(() => {
                    string text = Lines(input, original);
                    byte[] bytes = Encode(encoding, text);
                    Replace(path, source, bytes);
                    return new Data { Text = text, Bytes = bytes };
                });
                original = stored.Text; source = stored.Bytes; originalView = input; IsDirty = false;
                metadata = Size(source.Length);
                UpdateEditor();
                Message("Файл сохранён  ·  Предыдущая версия доступна");
                if (Saved != null) Saved();
                return true;
            } catch (Exception ex) { Message(ex.Message, true); return false; }
            finally { editor.IsReadOnly = false; tools.IsEnabled = true; }
        }

        async Task RestoreAsync()
        {
            int id = generation;
            string file = BackupPath(CurrentPath);
            try {
                var old = await Task.Run(() => Decode(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser), false));
                if (id == generation && !IsDirty && !old.Partial) {
                    editor.Text = old.Text;
                    Message("Загружена предыдущая версия. Ctrl+S сохранит её на диск.");
                }
            } catch (Exception ex) { if (id == generation) Message(ex.Message, true); }
        }

        async Task SaveCopy()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog {
                FileName = Path.GetFileNameWithoutExtension(CurrentPath) + " (копия)" + Path.GetExtension(CurrentPath),
                InitialDirectory = Path.GetDirectoryName(CurrentPath),
                Title = "Сохранить копию в UTF-8",
                Filter = "Все файлы|*.*", OverwritePrompt = false
            };
            if (dialog.ShowDialog() != true) return;
            try {
                string text = Lines(editor.Text, original);
                byte[] bytes = new UTF8Encoding(false, true).GetBytes(text);
                using (var stream = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
                }
                IsDirty = false;
                await OpenAsync(dialog.FileName);
                if (Saved != null) Saved();
            } catch (Exception ex) { Message(ex.Message, true); }
        }
    }
}

