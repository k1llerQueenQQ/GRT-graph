using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ECUFlashEditor
{
    public partial class MainForm : Form
    {
        private byte[] firmwareData;
        private List<MemoryMap> memoryMaps;
        private PictureBox graphBox;
        private TreeView mapTreeView;
        private PropertyGrid valueEditor;
        private MemoryMap currentMap;
        private Label statusLabel;
        private TextBox searchTextBox;
        private Button searchButton;

        // Переменные для zoom
        private float zoomFactor = 1.0f;
        private PointF panOffset = PointF.Empty;
        private Point mouseDownPoint;
        private bool isPanning = false;

        public MainForm()
        {
            InitializeComponent();
            InitializeCustomComponents();
        }

        private void InitializeCustomComponents()
        {
            // Настройка главного меню
            MenuStrip mainMenu = new MenuStrip();
            ToolStripMenuItem fileMenu = new ToolStripMenuItem("Файл");
            ToolStripMenuItem openItem = new ToolStripMenuItem("Открыть", null, OpenFile_Click);
            ToolStripMenuItem saveItem = new ToolStripMenuItem("Сохранить", null, SaveFile_Click);
            ToolStripMenuItem exportItem = new ToolStripMenuItem("Экспорт графика", null, ExportGraph_Click);

            fileMenu.DropDownItems.Add(openItem);
            fileMenu.DropDownItems.Add(saveItem);
            fileMenu.DropDownItems.Add(exportItem);
            mainMenu.Items.Add(fileMenu);

            // Панель инструментов
            ToolStrip toolStrip = new ToolStrip();
            ToolStripButton openBtn = new ToolStripButton("Открыть");
            ToolStripButton saveBtn = new ToolStripButton("Сохранить");
            ToolStripButton zoomInBtn = new ToolStripButton("+");
            ToolStripButton zoomOutBtn = new ToolStripButton("-");
            ToolStripButton resetZoomBtn = new ToolStripButton("Сброс");

            openBtn.Click += OpenFile_Click;
            saveBtn.Click += SaveFile_Click;
            zoomInBtn.Click += ZoomIn_Click;
            zoomOutBtn.Click += ZoomOut_Click;
            resetZoomBtn.Click += ResetZoom_Click;

            toolStrip.Items.Add(openBtn);
            toolStrip.Items.Add(saveBtn);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(zoomInBtn);
            toolStrip.Items.Add(zoomOutBtn);
            toolStrip.Items.Add(resetZoomBtn);

            // Панель поиска
            Panel searchPanel = new Panel();
            searchPanel.Height = 30;
            searchPanel.Dock = DockStyle.Top;

            searchTextBox = new TextBox();
            searchTextBox.PlaceholderText = "Поиск по адресу или имени...";
            searchTextBox.Dock = DockStyle.Fill;
            searchTextBox.KeyPress += SearchTextBox_KeyPress;

            searchButton = new Button();
            searchButton.Text = "Найти";
            searchButton.Dock = DockStyle.Right;
            searchButton.Width = 80;
            searchButton.Click += SearchButton_Click;

            searchPanel.Controls.Add(searchTextBox);
            searchPanel.Controls.Add(searchButton);

            // Сплиттер для разделения областей
            SplitContainer mainSplitter = new SplitContainer();
            mainSplitter.Dock = DockStyle.Fill;
            mainSplitter.Orientation = Orientation.Vertical;
            mainSplitter.SplitterDistance = 250;

            // Левая панель - дерево карт
            mapTreeView = new TreeView();
            mapTreeView.Dock = DockStyle.Fill;
            mapTreeView.AfterSelect += MapTreeView_AfterSelect;

            // Правая панель - диаграмма и редактор
            SplitContainer rightSplitter = new SplitContainer();
            rightSplitter.Dock = DockStyle.Fill;
            rightSplitter.Orientation = Orientation.Horizontal;
            rightSplitter.SplitterDistance = 300;

            // Верхняя правая панель - редактор значений
            valueEditor = new PropertyGrid();
            valueEditor.Dock = DockStyle.Fill;
            valueEditor.PropertyValueChanged += ValueEditor_PropertyValueChanged;

            // Нижняя правая панель - график
            graphBox = new PictureBox();
            graphBox.Dock = DockStyle.Fill;
            graphBox.BackColor = Color.White;
            graphBox.BorderStyle = BorderStyle.FixedSingle;
            graphBox.Paint += GraphBox_Paint;
            graphBox.MouseDown += GraphBox_MouseDown;
            graphBox.MouseMove += GraphBox_MouseMove;
            graphBox.MouseUp += GraphBox_MouseUp;
            graphBox.MouseWheel += GraphBox_MouseWheel;

            rightSplitter.Panel1.Controls.Add(valueEditor);
            rightSplitter.Panel2.Controls.Add(graphBox);

            mainSplitter.Panel1.Controls.Add(mapTreeView);
            mainSplitter.Panel2.Controls.Add(rightSplitter);

            // Статус бар
            statusLabel = new Label();
            statusLabel.Dock = DockStyle.Bottom;
            statusLabel.Height = 20;
            statusLabel.Text = "Готово";
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.BackColor = SystemColors.ControlDark;

            // Добавляем элементы на форму
            Controls.AddRange(new Control[] { mainSplitter, searchPanel, toolStrip, mainMenu, statusLabel });
            MainMenuStrip = mainMenu;
        }

        private void GraphBox_Paint(object sender, PaintEventArgs e)
        {
            if (currentMap == null || currentMap.Values == null || currentMap.Values.Length == 0)
            {
                DrawNoDataMessage(e.Graphics);
                return;
            }

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            int width = graphBox.Width;
            int height = graphBox.Height;
            int padding = 40;

            // Вычисляем видимую область с учетом zoom и pan
            RectangleF visibleArea = CalculateVisibleArea(width, height, padding);

            DrawGrid(g, width, height, padding, visibleArea);
            DrawGraph(g, width, height, padding, visibleArea);
            DrawAxisLabels(g, width, height, padding, visibleArea);
        }

        private RectangleF CalculateVisibleArea(int width, int height, int padding)
        {
            float graphWidth = (width - 2 * padding) / zoomFactor;
            float graphHeight = (height - 2 * padding) / zoomFactor;

            return new RectangleF(
                panOffset.X - padding / zoomFactor,
                panOffset.Y - padding / zoomFactor,
                graphWidth,
                graphHeight
            );
        }

        private void DrawGrid(Graphics g, int width, int height, int padding, RectangleF visibleArea)
        {
            Pen gridPen = new Pen(Color.LightGray, 1);
            Pen axisPen = new Pen(Color.Black, 2);

            // Вертикальные линии сетки
            for (int x = (int)visibleArea.Left; x <= visibleArea.Right; x += 50)
            {
                if (x % 100 == 0) continue; // Пропускаем линии, которые будут осями
                float screenX = padding + (x - visibleArea.Left) * zoomFactor;
                g.DrawLine(gridPen, screenX, padding, screenX, height - padding);
            }

            // Горизонтальные линии сетки
            for (int y = (int)visibleArea.Top; y <= visibleArea.Bottom; y += 10)
            {
                if (y % 50 == 0) continue; // Пропускаем линии, которые будут осями
                float screenY = height - padding - (y - visibleArea.Top) * zoomFactor;
                g.DrawLine(gridPen, padding, screenY, width - padding, screenY);
            }

            // Оси
            g.DrawLine(axisPen, padding, height - padding, width - padding, height - padding); // X axis
            g.DrawLine(axisPen, padding, padding, padding, height - padding); // Y axis
        }

        private void DrawGraph(Graphics g, int width, int height, int padding, RectangleF visibleArea)
        {
            if (currentMap.Values.Length < 2) return;

            Pen dataPen = new Pen(Color.Blue, 2);
            Pen pointPen = new Pen(Color.Red, 3);
            Brush pointBrush = Brushes.Red;

            int startIndex = Math.Max(0, (int)visibleArea.Left);
            int endIndex = Math.Min(currentMap.Values.Length - 1, (int)visibleArea.Right);

            // Рисуем линии
            for (int i = startIndex; i < endIndex; i++)
            {
                float x1 = padding + (i - visibleArea.Left) * zoomFactor;
                float x2 = padding + ((i + 1) - visibleArea.Left) * zoomFactor;

                float y1 = height - padding - (currentMap.Values[i] - visibleArea.Top) * zoomFactor;
                float y2 = height - padding - (currentMap.Values[i + 1] - visibleArea.Top) * zoomFactor;

                g.DrawLine(dataPen, x1, y1, x2, y2);
            }

            // Рисуем точки для ключевых значений
            for (int i = startIndex; i <= endIndex; i += Math.Max(1, currentMap.Values.Length / 20))
            {
                float x = padding + (i - visibleArea.Left) * zoomFactor;
                float y = height - padding - (currentMap.Values[i] - visibleArea.Top) * zoomFactor;

                g.FillEllipse(pointBrush, x - 2, y - 2, 4, 4);
            }
        }

        private void DrawAxisLabels(Graphics g, int width, int height, int padding, RectangleF visibleArea)
        {
            Font labelFont = new Font("Arial", 8);
            Brush labelBrush = Brushes.Black;

            // Подписи оси X
            for (int x = ((int)visibleArea.Left / 100) * 100; x <= visibleArea.Right; x += 100)
            {
                if (x < 0) continue;
                float screenX = padding + (x - visibleArea.Left) * zoomFactor;
                g.DrawString($"0x{x:X}", labelFont, labelBrush, screenX - 15, height - padding + 5);
            }

            // Подписи оси Y
            for (int y = ((int)visibleArea.Top / 50) * 50; y <= visibleArea.Bottom; y += 50)
            {
                if (y < 0) continue;
                float screenY = height - padding - (y - visibleArea.Top) * zoomFactor;
                g.DrawString(y.ToString(), labelFont, labelBrush, 5, screenY - 8);
            }

            // Заголовок
            g.DrawString($"Карта: {currentMap.Name} (0x{currentMap.Address:X4} - 0x{currentMap.Address + currentMap.Length:X4})",
                new Font("Arial", 10, FontStyle.Bold), Brushes.Black, padding, 10);
        }

        private void DrawNoDataMessage(Graphics g)
        {
            g.Clear(Color.White);
            g.DrawString("Нет данных для отображения",
                new Font("Arial", 14, FontStyle.Bold),
                Brushes.Black,
                graphBox.Width / 2 - 100,
                graphBox.Height / 2 - 20);
        }

        private void GraphBox_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                isPanning = true;
                mouseDownPoint = e.Location;
                graphBox.Cursor = Cursors.Hand;
            }
        }

        private void GraphBox_MouseMove(object sender, MouseEventArgs e)
        {
            if (isPanning)
            {
                panOffset.X += (mouseDownPoint.X - e.X) / zoomFactor;
                panOffset.Y -= (mouseDownPoint.Y - e.Y) / zoomFactor;
                mouseDownPoint = e.Location;
                graphBox.Invalidate();
            }
        }

        private void GraphBox_MouseUp(object sender, MouseEventArgs e)
        {
            isPanning = false;
            graphBox.Cursor = Cursors.Default;
        }

        private void GraphBox_MouseWheel(object sender, MouseEventArgs e)
        {
            float zoomSpeed = 0.2f;
            float oldZoom = zoomFactor;

            if (e.Delta > 0)
                zoomFactor *= (1 + zoomSpeed);
            else
                zoomFactor /= (1 + zoomSpeed);

            zoomFactor = Math.Max(0.1f, Math.Min(zoomFactor, 10f));

            // Корректируем pan offset для zoom к курсору
            PointF mousePos = new PointF(e.X, e.Y);
            panOffset.X += (mousePos.X / oldZoom - mousePos.X / zoomFactor);
            panOffset.Y += (mousePos.Y / oldZoom - mousePos.Y / zoomFactor);

            graphBox.Invalidate();
        }

        private void ZoomIn_Click(object sender, EventArgs e)
        {
            zoomFactor *= 1.2f;
            zoomFactor = Math.Min(zoomFactor, 10f);
            graphBox.Invalidate();
        }

        private void ZoomOut_Click(object sender, EventArgs e)
        {
            zoomFactor /= 1.2f;
            zoomFactor = Math.Max(zoomFactor, 0.1f);
            graphBox.Invalidate();
        }

        private void ResetZoom_Click(object sender, EventArgs e)
        {
            zoomFactor = 1.0f;
            panOffset = PointF.Empty;
            graphBox.Invalidate();
        }

        private void OpenFile_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Файлы прошивок (*.bin;*.hex;*.mot)|*.bin;*.hex;*.mot|Все файлы (*.*)|*.*";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    LoadFirmware(ofd.FileName);
                }
            }
        }

        private void LoadFirmware(string filePath)
        {
            try
            {
                statusLabel.Text = "Загрузка файла...";
                Application.DoEvents();

                firmwareData = File.ReadAllBytes(filePath);
                AnalyzeFirmware();
                UpdateMapTree();

                if (memoryMaps.Count > 0)
                {
                    mapTreeView.SelectedNode = mapTreeView.Nodes[0].Nodes[0];
                    UpdateChart(memoryMaps[0]);
                }

                statusLabel.Text = $"Загружено: {Path.GetFileName(filePath)}, {firmwareData.Length} байт, {memoryMaps.Count} карт";
                Text = $"ECU Flash Editor - {Path.GetFileName(filePath)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка загрузки файла: {ex.Message}", "Ошибка",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                statusLabel.Text = "Ошибка загрузки файла";
            }
        }

        private void AnalyzeFirmware()
        {
            memoryMaps = new List<MemoryMap>();

            if (firmwareData == null || firmwareData.Length == 0)
                return;

            // Создаем несколько демонстрационных карт
            int mapSize = Math.Min(500, firmwareData.Length / 10);

            for (int i = 0; i < Math.Min(firmwareData.Length, 10000); i += mapSize)
            {
                int length = Math.Min(mapSize, firmwareData.Length - i);
                byte[] mapData = new byte[length];
                Array.Copy(firmwareData, i, mapData, 0, length);

                memoryMaps.Add(new MemoryMap
                {
                    Name = $"Карта_0x{i:X4}",
                    Address = i,
                    Length = length,
                    Values = mapData
                });
            }
        }

        private void UpdateMapTree()
        {
            mapTreeView.Nodes.Clear();

            TreeNode rootNode = new TreeNode("Карты памяти");
            foreach (var map in memoryMaps)
            {
                TreeNode mapNode = new TreeNode($"{map.Name} (0x{map.Address:X4}-0x{map.Address + map.Length:X4})");
                mapNode.Tag = map;
                rootNode.Nodes.Add(mapNode);
            }

            mapTreeView.Nodes.Add(rootNode);
            rootNode.Expand();
        }

        private void UpdateChart(MemoryMap map)
        {
            currentMap = map;
            graphBox.Invalidate();

            if (valueEditor != null)
            {
                valueEditor.SelectedObject = map;
            }
        }

        private void MapTreeView_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node != null && e.Node.Tag is MemoryMap selectedMap)
            {
                UpdateChart(selectedMap);
            }
        }

        private void ValueEditor_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            // Обновляем график при изменении значений
            graphBox.Invalidate();
        }

        private void SaveFile_Click(object sender, EventArgs e)
        {
            if (firmwareData == null)
            {
                MessageBox.Show("Нет данных для сохранения", "Ошибка",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "Бинарные файлы (*.bin)|*.bin|Все файлы (*.*)|*.*";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    File.WriteAllBytes(sfd.FileName, firmwareData);
                    MessageBox.Show("Файл успешно сохранен!", "Сохранение",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    statusLabel.Text = "Файл сохранен: " + Path.GetFileName(sfd.FileName);
                }
            }
        }

        private void ExportGraph_Click(object sender, EventArgs e)
        {
            if (currentMap == null)
            {
                MessageBox.Show("Нет данных для экспорта", "Ошибка",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "PNG файлы (*.png)|*.png|JPEG файлы (*.jpg)|*.jpg|BMP файлы (*.bmp)|*.bmp";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    using (Bitmap bmp = new Bitmap(graphBox.Width, graphBox.Height))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.White);
                            PaintEventArgs args = new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
                            GraphBox_Paint(graphBox, args);
                        }
                        bmp.Save(sfd.FileName);
                    }
                    statusLabel.Text = "График экспортирован: " + Path.GetFileName(sfd.FileName);
                }
            }
        }

        private void SearchButton_Click(object sender, EventArgs e)
        {
            SearchMaps();
        }

        private void SearchTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == (char)Keys.Enter)
            {
                SearchMaps();
                e.Handled = true;
            }
        }

        private void SearchMaps()
        {
            string searchText = searchTextBox.Text.Trim();
            if (string.IsNullOrEmpty(searchText)) return;

            foreach (TreeNode node in mapTreeView.Nodes[0].Nodes)
            {
                if (node.Tag is MemoryMap map)
                {
                    if (map.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                        map.Address.ToString("X").Contains(searchText, StringComparison.OrdinalIgnoreCase))
                    {
                        mapTreeView.SelectedNode = node;
                        node.EnsureVisible();
                        break;
                    }
                }
            }
        }
    }

    public class MemoryMap
    {
        public string Name { get; set; }
        public int Address { get; set; }
        public int Length { get; set; }
        public byte[] Values { get; set; }

        public string HexPreview
        {
            get
            {
                if (Values == null || Values.Length == 0) return "";
                int previewLength = Math.Min(16, Values.Length);
                return BitConverter.ToString(Values, 0, previewLength).Replace("-", " ") +
                       (Values.Length > previewLength ? "..." : "");
            }
        }

        public byte MinValue => Values?.Min() ?? 0;
        public byte MaxValue => Values?.Max() ?? 0;
        public double AverageValue => Values?.Average(x => x) ?? 0;

        public override string ToString() => $"{Name} (0x{Address:X4}-0x{Address + Length:X4})";
    }
}