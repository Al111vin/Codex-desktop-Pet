using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;
using QibaiDesktop;

static class StartWithCodexChecks
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static XElement Activation(string sid, string application, int result, int eventId)
    {
        return new XElement("Event",new XElement("System",new XElement("EventID",eventId),
                new XElement("Security",new XAttribute("UserID",sid))),
            new XElement("EventData",
                new XElement("Data",new XAttribute("Name","ApplicationId"),application),
                new XElement("Data",new XAttribute("Name","Result"),result)));
    }

    static void Main()
    {
        const string sid = "S-1-5-21-1-2-3-1001", other = "S-1-5-21-1-2-3-1002";
        const string app = "OpenAI.Codex_2p2nqsd0c76g0!App";
        string exe = Path.Combine(Path.GetTempPath(), @"Qibai & friends\Qibai.exe");
        var task = XElement.Parse(StartWithCodex.Definition(sid,exe).ToString());
        var n = task.Name.Namespace;
        Check(StartWithCodex.IsOwned(task,sid) && !StartWithCodex.IsOwned(task,other),"user ownership");
        Check(StartWithCodex.Matches(task,sid,exe) && !StartWithCodex.Matches(task,sid,exe+".moved"),"portable path");
        Check((string)task.Descendants(n+"Arguments").Single()=="--from-codex","quiet reactivation argument");

        var sub = XElement.Parse((string)task.Descendants(n+"Subscription").Single());
        var select = sub.Descendants("Select").Single();
        Check((string)select.Attribute("Path")=="Microsoft-Windows-TWinUI/Operational","activation channel");
        var events = new XDocument(new XElement("Events",
            Activation(sid,app,0,1621), Activation(other,app,0,1621),
            Activation(sid,app,0,103), Activation(sid,app,1,1621), Activation(sid,"OtherApp",0,1621)));
        Check(events.Root.XPathSelectElements(select.Value).Single()==events.Root.Elements().First(),"success, app, user and event filters");

        var modified = new XElement(task);
        modified.Descendants(n+"Source").Single().Remove();
        Check(!StartWithCodex.IsOwned(modified,sid),"foreign task must not be touched");
        modified = new XElement(task);
        modified.Descendants(n+"Triggers").Single().Add(new XElement(n+"LogonTrigger"));
        Check(!StartWithCodex.Matches(modified,sid,exe),"extra trigger must not count as configured");
        modified = new XElement(task);
        modified.Descendants(n+"Actions").Single().Add(new XElement(n+"Exec"));
        Check(!StartWithCodex.Matches(modified,sid,exe),"extra action must not count as configured");
    }
}
