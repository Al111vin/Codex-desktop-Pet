using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    sealed partial class CodexActivity
    {
        public sealed class PlanStep
        {
            public readonly string Text, Status;
            internal PlanStep(string text,string status){Text=text;Status=status;}
        }
        public sealed class TaskView
        {
            public readonly string Title, State;
            public readonly PlanStep[] Steps;
            public readonly int Completed;
            internal TaskView(string title,string state,PlanStep[] steps)
            {
                Title=title ?? "";State=state;Steps=steps;
                foreach(var step in steps)if(step.Status=="completed")Completed++;
            }
        }

        const int MaxPlanBytes=64*1024;
        static readonly PlanStep[] EmptySteps=new PlanStep[0];
        readonly JavaScriptSerializer planJson=new JavaScriptSerializer {MaxJsonLength=MaxPlanBytes,RecursionLimit=24};

        static string OneLine(string value,int limit)
        {
            if(String.IsNullOrWhiteSpace(value))return "";
            var text=new StringBuilder();
            bool space=false;
            foreach(char ch in value){
                if(Char.IsWhiteSpace(ch) || Char.IsControl(ch)){space=true;continue;}
                if(space && text.Length>0)text.Append(' ');
                space=false;
                text.Append(ch);
                if(text.Length>=limit)break;
            }
            if(text.Length>0 && Char.IsHighSurrogate(text[text.Length-1]))text.Length--;
            return text.ToString();
        }
        static void SetTitle(Cursor c,string value)
        {
            value=OneLine(value,160);
            if(value==c.Title)return;
            c.Title=value;
            if(c.Task!=null)c.Task=new TaskView(value,c.Task.State,c.Task.Steps);
        }
        static bool IsPlanRecord(Cursor c,string envelope,string ev,int payload)
        {
            if(envelope=="event_msg")return ev=="plan_update" || ev=="plan_updated";
            if(envelope!="response_item")return false;
            if(ev=="function_call_output")return c.PlanCall!=null &&
                Header.Word(c.Prefix,c.Used,Header.Member(c.Prefix,c.Used,payload,"call_id"))==c.PlanCall;
            if(ev!="function_call")return false;
            string name=Header.Word(c.Prefix,c.Used,Header.Member(c.Prefix,c.Used,payload,"name"));
            return name=="update_plan" || name=="functions.update_plan";
        }
        static void AppendRecord(Cursor c,byte[] input,int offset,int count)
        {
            if(c.Truncated || count==0)return;
            int first=Math.Min(count,c.Prefix.Length-c.Used);
            if(first>0){Buffer.BlockCopy(input,offset,c.Prefix,c.Used,first);c.Used+=first;}
            if(first==count)return;
            int obj=Header.Member(c.Prefix,c.Used,0,"payload");
            string envelope=Header.Word(c.Prefix,c.Used,Header.Member(c.Prefix,c.Used,0,"type"));
            string ev=Header.Word(c.Prefix,c.Used,Header.Member(c.Prefix,c.Used,obj,"type"));
            // Only an identified plan may grow beyond the small lifecycle header.
            // Tool output, transcripts and image data are skipped in-place.
            if(!c.Active || !IsPlanRecord(c,envelope,ev,obj) || c.Used+count-first>MaxPlanBytes)
            {c.Truncated=true;return;}
            int needed=c.Used+count-first;
            Array.Resize(ref c.Prefix,Math.Min(MaxPlanBytes,Math.Max(needed,c.Prefix.Length*2)));
            Buffer.BlockCopy(input,offset+first,c.Prefix,c.Used,count-first);c.Used=needed;
        }
        static object Field(Dictionary<string,object> obj,string name)
        {object value;return obj!=null && obj.TryGetValue(name,out value)?value:null;}
        static PlanStep[] StepsFrom(Dictionary<string,object> args)
        {
            var items=Field(args,"plan") as System.Collections.IList;
            if(items==null)return null;
            var steps=new List<PlanStep>(items.Count);
            foreach(object item in items){
                var row=item as Dictionary<string,object>;
                string title=OneLine(Field(row,"step") as string,240);
                string status=Field(row,"status") as string;
                if(status=="inProgress")status="in_progress";
                if(title.Length==0 || (status!="pending" && status!="in_progress" && status!="completed"))return null;
                steps.Add(new PlanStep(title,status));
            }
            return steps.ToArray();
        }
        void ReadPlan(Cursor c,string envelope,string ev)
        {
            try{
                var msg=planJson.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(c.Prefix,0,c.Used));
                var data=Field(msg,"payload") as Dictionary<string,object>;
                Guid id;
                if(Guid.TryParse(Field(data,"turn_id") as string,out id) && c.Turn!=id)return;
                PlanStep[] steps=null;
                if(envelope=="event_msg"){
                    steps=StepsFrom(data);
                    if(steps!=null){c.PlanCall=null;c.PendingPlan=null;}
                }
                else if(ev=="function_call"){
                    var encoded=Field(data,"arguments") as string;
                    var args=encoded!=null?planJson.Deserialize<Dictionary<string,object>>(encoded):
                        Field(data,"arguments") as Dictionary<string,object>;
                    c.PendingPlan=StepsFrom(args);
                    c.PlanCall=c.PendingPlan==null?null:Field(data,"call_id") as string;
                    return;
                }else{
                    string result=Field(data,"output") as string;
                    if(String.Equals((result??"").Trim(),"Plan updated",StringComparison.OrdinalIgnoreCase))steps=c.PendingPlan;
                    c.PlanCall=null;c.PendingPlan=null;
                }
                if(steps==null)return;
                c.Task=new TaskView(c.Title,"working",steps);
                DateTimeOffset when;
                if(DateTimeOffset.TryParse(Field(msg,"timestamp") as string,CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out when))
                    c.TaskTime=when.UtcDateTime;
            }catch(ArgumentException){ }catch(InvalidOperationException){ }
             catch(FormatException){ }catch(OverflowException){ }
        }
    }
}
