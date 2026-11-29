using System;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CSharp.RuntimeBinder;

namespace QibaiDesktop
{
    internal static class StartWithCodex
    {
        internal const string LaunchArgument = "--from-codex";
        const string OwnerMarker = "QibaiPet.StartWithCodex.v1";
        const string LogName = "Microsoft-Windows-TWinUI/Operational";
        const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!App";
        const int TaskCreate = 2, TaskUpdate = 4, InteractiveToken = 3;
        static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        static string Subscription(string sid)
        {
            string xpath = "*[System[(EventID=1621) and Security[@UserID='" + sid +
                "']] and EventData[Data[@Name='ApplicationId']='" + AppId + "' and Data[@Name='Result']='0']]";
            return new XElement("QueryList", new XElement("Query", new XAttribute("Id", 0),
                new XAttribute("Path", LogName), new XElement("Select", new XAttribute("Path", LogName), xpath)))
                .ToString(SaveOptions.DisableFormatting);
        }

        internal static XElement Definition(string sid, string executable)
        {
            XNamespace n = TaskNs;
            return new XElement(n+"Task", new XAttribute("version","1.2"),
                new XElement(n+"RegistrationInfo",
                    new XElement(n+"Description","Opens Qibai when this user starts the Codex desktop app."),
                    new XElement(n+"Source",OwnerMarker)),
                new XElement(n+"Triggers", new XElement(n+"EventTrigger",
                    new XElement(n+"Subscription",Subscription(sid)))),
                new XElement(n+"Principals", new XElement(n+"Principal",new XAttribute("id","User"),
                    new XElement(n+"UserId",sid),new XElement(n+"LogonType","InteractiveToken"),
                    new XElement(n+"RunLevel","LeastPrivilege"))),
                new XElement(n+"Settings",
                    new XElement(n+"MultipleInstancesPolicy","IgnoreNew"),
                    new XElement(n+"DisallowStartIfOnBatteries",false),
                    new XElement(n+"StopIfGoingOnBatteries",false),
                    new XElement(n+"ExecutionTimeLimit","PT0S")),
                new XElement(n+"Actions",new XAttribute("Context","User"),new XElement(n+"Exec",
                    new XElement(n+"Command",executable),new XElement(n+"Arguments",LaunchArgument),
                    new XElement(n+"WorkingDirectory",Path.GetDirectoryName(executable)))));
        }

        internal static bool IsOwned(XElement task, string sid)
        {
            XNamespace n = TaskNs;
            if (task.Name != n+"Task" ||
                (string)task.Descendants(n+"RegistrationInfo").Elements(n+"Source").SingleOrDefault() != OwnerMarker)
                return false;
            string user = (string)task.Descendants(n+"Principal").Elements(n+"UserId").SingleOrDefault();
            if (String.Equals(user,sid,StringComparison.OrdinalIgnoreCase)) return true;
            if (String.IsNullOrWhiteSpace(user) || user.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase)) return false;
            // Some Windows versions export an account name instead of a numeric SID.
            try { return new NTAccount(user).Translate(typeof(SecurityIdentifier)).Value == sid; }
            catch (IdentityNotMappedException) { return false; }
        }

        internal static bool Matches(XElement task, string sid, string executable)
        {
            XNamespace n = TaskNs;
            var triggers = task.Descendants(n+"Triggers").Elements().ToArray();
            var actions = task.Descendants(n+"Actions").Elements().ToArray();
            if (triggers.Length != 1 || actions.Length != 1) return false;
            var trigger = triggers[0];
            var action = actions[0];
            return trigger.Name==n+"EventTrigger" && (bool?)trigger.Element(n+"Enabled")!=false &&
                (string)trigger.Element(n+"Subscription")==Subscription(sid) && action.Name==n+"Exec" &&
                String.Equals((string)action.Element(n+"Command"),executable,StringComparison.OrdinalIgnoreCase) &&
                (string)action.Element(n+"Arguments")==LaunchArgument;
        }

        public static bool IsEnabled(string exePath) { return AccessTask(exePath, null); }
        public static void SetEnabled(string exePath, bool enabled) { AccessTask(exePath, enabled); }

        static bool AccessTask(string exePath, bool? requested)
        {
            dynamic service = null, folder = null, registered = null, written = null;
            try {
                string sid;
                using (var user = WindowsIdentity.GetCurrent()) { sid = user.User.Value; }
                string name = "QibaiPet - Start with Codex - " + sid;
                string executable = Path.GetFullPath(exePath);
                service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
                service.Connect();
                folder = service.GetFolder(@"\");
                try { registered = folder.GetTask(name); }
                catch (Exception e) {
                    // Missing-file HRESULTs may surface as COMException or IOException.
                    if (e.HResult != unchecked((int)0x80070002) && e.HResult != unchecked((int)0x80070003)) throw;
                }

                bool current = false;
                if (registered != null) {
                    var task = XElement.Parse((string)registered.Xml);
                    if (!IsOwned(task,sid)) throw new InvalidOperationException("The task belongs to another application.");
                    current = (bool)registered.Enabled && Matches(task,sid,executable);
                }
                if (!requested.HasValue) return current;
                if (!requested.Value) {
                    if (registered != null) folder.DeleteTask(name,0);
                    return false;
                }
                if (current) return true;

                using (var log = new EventLogConfiguration(LogName)) {
                    if (!log.IsEnabled) throw new InvalidOperationException("Windows app activation events are disabled.");
                }
                string xml = Definition(sid,executable).ToString(SaveOptions.DisableFormatting);
                // An unexpected task at this name must never be overwritten by a create.
                int mode = registered == null ? TaskCreate : TaskUpdate;
                written = folder.RegisterTask(name,xml,mode,sid,null,InteractiveToken,null);
                if (!(bool)written.Enabled || !Matches(XElement.Parse((string)written.Xml),sid,executable))
                    throw new InvalidOperationException("Windows returned a different task configuration.");
                return true;
            }
            catch (Exception e) {
                if (!(e is COMException || e is UnauthorizedAccessException || e is IOException ||
                      e is SecurityException || e is EventLogException || e is XmlException ||
                      e is RuntimeBinderException || e is ArgumentException || e is TypeLoadException)) throw;
                throw new InvalidOperationException("Windows could not access the Qibai activation task.",e);
            }
            finally {
                Release((object)written); Release((object)registered);
                Release((object)folder); Release((object)service);
            }
        }
        static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }
    }
}
