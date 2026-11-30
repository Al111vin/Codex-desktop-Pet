using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        WeeklyUsage weeklyUsage;
        WeeklyUsage.View displayedUsage;
        bool displayedUsageEnglish;
        long nextQuotaPoll, nextQuotaRefresh;

        void OpenQuotaHeader()
        {
            if(weeklyUsage==null)
                weeklyUsage=qa?new WeeklyUsage(dataFolder):new WeeklyUsage();
            weeklyUsage.Refresh();
            long now=time.ElapsedMilliseconds;
            nextQuotaRefresh=now+60000;
            nextQuotaPoll=now+200;
            UpdateQuotaTitle(true);
        }

        void PollVisibleQuota(long now)
        {
            if(weeklyUsage==null){OpenQuotaHeader();return;}
            if(now<nextQuotaPoll)return;
            nextQuotaPoll=now+200;
            if(now>=nextQuotaRefresh){
                nextQuotaRefresh=now+((menu.Visible || panelRequested)?60000:180000);
                weeklyUsage.Refresh();
            }
            UpdateQuotaTitle();
        }

        void UpdateQuotaTitle(bool force = false)
        {
            if(menuTitle==null)return;
            var view=weeklyUsage==null?null:weeklyUsage.Snapshot;
            if(!force && view!=null && Object.ReferenceEquals(view,displayedUsage) && displayedUsageEnglish==IsEnglish)return;
            displayedUsage=view;
            displayedUsageEnglish=IsEnglish;

            string value;
            if(view!=null && view.State=="ready" && view.RemainingPercent>=0){
                string percent=view.RemainingPercent.ToString(CultureInfo.InvariantCulture)+"%";
                value=TextFor("剩余 "+percent,percent+" left");
            } else if(view!=null && view.State=="unavailable")
                value=TextFor("暂无数据","Unavailable");
            else
                value=TextFor("读取中…","Loading…");

            string suffix=TextFor("   周额度 · ","   Weekly limit · ") + value;
            string name=PetDisplayName;
            string displayName=name;
            var flags=TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int available=menuTitle.ContentRectangle.Width;
            if(TextRenderer.MeasureText(name+suffix,menuTitle.Font,Size.Empty,flags).Width > available){
                var starts=StringInfo.ParseCombiningCharacters(name);
                for(int i=starts.Length-1;i>=0;i--){
                    displayName=name.Substring(0,starts[i])+"…";
                    if(TextRenderer.MeasureText(displayName+suffix,menuTitle.Font,Size.Empty,flags).Width <= available)break;
                }
            }
            menuTitle.Text=(displayName+suffix).Replace("&","&&");
            menuTitle.AccessibleName=name+suffix;
            string help;
            if(view!=null && view.ResetsAtUtc.HasValue && view.State=="ready"){
                var local=view.ResetsAtUtc.Value.ToLocalTime();
                help=TextFor("重置时间 · "+local.ToString("M月d日 HH:mm",CultureInfo.GetCultureInfo("zh-CN")),
                             "Resets "+local.ToString("d MMM, HH:mm",CultureInfo.GetCultureInfo("en-GB")));
            } else {
                help=TextFor("当前 Codex 账户的每周使用额度","Weekly allowance for the current Codex account");
            }
            menuTitle.ToolTipText=displayName == name ? help : name + Environment.NewLine + help;
            menuTitle.AccessibleDescription=help;
        }
    }
}
