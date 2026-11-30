using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        bool IsEnglish { get; set; }
        readonly Dictionary<ToolStripItem,string[]> menuCaptions = new Dictionary<ToolStripItem,string[]>();
        ToolStripMenuItem chineseChoice, englishChoice;
        Color? customThemeColor;
        readonly Size menuRow = new Size(278,31);
        int menuDpi;

        string TextFor(string chinese,string english) { return IsEnglish ? english : chinese; }

        void SizeMenuForDisplay(Point screenPoint)
        {
            int dpi=Native.DpiAt(screenPoint);
            if(menuDpi==dpi)return;
            menuDpi=dpi;
            var renderer=(PetMenuRenderer)menu.Renderer;
            renderer.Scale=dpi/96f;
            var previousFont=menuFont;
            var previousTitle=titleFont;
            menuFont=new Font(previousFont.FontFamily,12*renderer.Scale,FontStyle.Regular,GraphicsUnit.Pixel);
            titleFont=new Font(menuFont,FontStyle.Bold);
            menu.Font=menuFont;
            menuTitle.Font=titleFont;
            int pad=renderer.Px(5);
            menu.Padding=new Padding(pad,renderer.Px(6),pad,renderer.Px(6));
            foreach(ToolStripItem row in menu.Items){
                if(row is ToolStripSeparator)continue;
                bool label=row is ToolStripLabel;
                row.Size=new Size(renderer.Px(menuRow.Width),renderer.Px(label?29:menuRow.Height));
                if(label)row.Padding=new Padding(renderer.Px(12),0,0,0);
                var group = row as ToolStripDropDownItem;
                if (group != null && group.HasDropDownItems) {
                    group.DropDown.Font = menuFont;
                    group.DropDown.Padding = new Padding(pad);
                    foreach (ToolStripItem child in group.DropDownItems)
                        child.Size = new Size(renderer.Px(172), renderer.Px(menuRow.Height));
                }
            }
            previousTitle.Dispose();
            previousFont.Dispose();
        }

        void RegisterCaption(ToolStripItem item,string chinese,string english)
        {
            menuCaptions.Add(item,new[]{chinese,english});
        }
        ToolStripMenuItem AddSubmenu(string chinese, string english, string icon, PetMenuRenderer renderer)
        {
            var group = new ToolStripMenuItem { AutoSize=false, Size=menuRow, Tag=icon };
            RegisterCaption(group, chinese, english);
            var sub = (ToolStripDropDownMenu)group.DropDown;
            sub.Renderer=renderer; sub.Font=menuFont; sub.ForeColor=palette.Text; sub.BackColor=palette.Paper;
            sub.ShowImageMargin=false; sub.ShowCheckMargin=false; sub.Padding=new Padding(5,5,5,5);
            menu.Items.Add(group);
            return group;
        }
        void AddLanguageMenu(PetMenuRenderer renderer)
        {
            var languages = AddSubmenu("语言 / Language", "Language / 语言", "language", renderer);
            languages.Paint += renderer.Icon;
            chineseChoice=LanguageChoice("简体中文",false,renderer);
            englishChoice=LanguageChoice("English",true,renderer);
            languages.DropDownItems.Add(chineseChoice); languages.DropDownItems.Add(englishChoice);
        }
        void AddThemeColorMenu(PetMenuRenderer renderer)
        {
            var colors = AddSubmenu("主题颜色", "Theme color", "swatch", renderer);
            colors.Paint += delegate(object sender, PaintEventArgs e) {
                int size = renderer.Px(14);
                var bounds = new Rectangle(renderer.Px(20) - size / 2, (colors.Height - size) / 2, size, size);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(palette.ThemeColor))
                using (var border = new Pen(palette.Muted, renderer.Scale)) {
                    e.Graphics.FillEllipse(fill, bounds);
                    e.Graphics.DrawEllipse(border, bounds);
                }
            };
            var custom = new ToolStripMenuItem { AutoSize=false, Size=menuRow, Tag="choice" };
            RegisterCaption(custom, "自定义颜色…", "Custom color…");
            custom.Click += delegate {
                menu.Close();
                using (var picker = new ColorDialog { Color=palette.ThemeColor, FullOpen=true, AnyColor=true }) {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    SetThemeColor(picker.Color);
                    Save();
                }
            };
            var reset = new ToolStripMenuItem { AutoSize=false, Size=menuRow, Tag="reset" };
            RegisterCaption(reset, "恢复默认颜色", "Restore default");
            reset.Paint += renderer.Icon;
            reset.Click += delegate { SetThemeColor(null); Save(); };
            colors.DropDownItems.Add(custom);
            colors.DropDownItems.Add(reset);
        }
        static Color? ReadThemeColor(string value)
        {
            int rgb;
            if (value == null || value.Length != 7 || value[0] != '#' ||
                !int.TryParse(value.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
                return null;
            return Color.FromArgb(rgb >> 16, (rgb >> 8) & 255, rgb & 255);
        }
        void SetThemeColor(Color? color)
        {
            customThemeColor = color;
            palette.SetTheme(color ?? palette.DefaultThemeColor);
            toolbar.RefreshTheme();
            response.RefreshTheme();
            taskPanel.RefreshTheme();
        }
        ToolStripMenuItem LanguageChoice(string title,bool english,PetMenuRenderer renderer)
        {
            var item = new ToolStripMenuItem(title) {
                AccessibleName=title, AutoSize=false, Size=new Size(135,31), Tag="choice"
            };
            item.Paint+=renderer.Icon;
            item.Click+=delegate {
                if(IsEnglish==english)return;
                IsEnglish=english;
                RefreshLocalizedMenu();
                UpdateQuotaTitle();
                Save();
                if(started)UpdatePetControls(time.ElapsedMilliseconds);
            };
            return item;
        }
        void RefreshLocalizedMenu()
        {
            Text=TextFor("绮白 · 桌宠","Qibai · Desktop Pet");
            AccessibleName=Text;
            menu.AccessibleName=TextFor("绮白选项","Qibai options");
            foreach(var entry in menuCaptions) {
                string label=entry.Value[IsEnglish ? 1 : 0];
                entry.Key.Text=label; entry.Key.AccessibleName=label;
            }
            chineseChoice.Checked=!IsEnglish;
            englishChoice.Checked=IsEnglish;
            toolbar.SetLanguage(IsEnglish);
            response.SetLanguage(IsEnglish);
            if(reaction.Length!=0 && lastTapZone>=0)reaction=CurrentTapLine();
            UpdateActivityItem();
        }
    }
}
