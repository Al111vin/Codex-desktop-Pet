using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        bool IsEnglish { get; set; }
        readonly Dictionary<ToolStripItem,string[]> menuCaptions = new Dictionary<ToolStripItem,string[]>();
        ToolStripMenuItem chineseChoice, englishChoice;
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
            }
            var choices=chineseChoice.Owner;
            choices.Font=menuFont;
            choices.Padding=new Padding(pad);
            chineseChoice.Size=englishChoice.Size=new Size(renderer.Px(135),renderer.Px(31));
            previousTitle.Dispose();
            previousFont.Dispose();
        }

        void RegisterCaption(ToolStripItem item,string chinese,string english)
        {
            menuCaptions.Add(item,new[]{chinese,english});
        }
        void AddLanguageMenu(PetMenuRenderer renderer)
        {
            var languages = new ToolStripMenuItem { AutoSize=false,Size=menuRow,Tag="language" };
            RegisterCaption(languages,"语言 / Language","Language / 语言");
            languages.Paint += renderer.Icon;
            var sub = (ToolStripDropDownMenu)languages.DropDown;
            sub.Renderer=renderer; sub.Font=menuFont; sub.ForeColor=palette.Text; sub.BackColor=palette.Paper;
            sub.ShowImageMargin=false; sub.ShowCheckMargin=false; sub.Padding=new Padding(5,5,5,5);
            chineseChoice=LanguageChoice("简体中文",false,renderer);
            englishChoice=LanguageChoice("English",true,renderer);
            sub.Items.Add(chineseChoice); sub.Items.Add(englishChoice);
            menu.Items.Add(languages);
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
