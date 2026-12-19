using System;
using System.Collections.Generic;
using TSM.Runtime;

public static class ModuleHostChecks
{
    private sealed class Probe : IRuntimeModule
    {
        private readonly string id;
        private readonly List<string> trace;
        private readonly string fail;
        public Probe(List<string> events, string name, string broken = null)
        {
            trace = events; id = name; fail = broken;
        }
        private void Mark(string stage)
        {
            trace.Add(id + stage);
            if (fail == stage) throw new Exception("injected failure");
        }
        public void PreInitPatching() => Mark("p");
        public void Initialize() => Mark("i");
        public void OnLoadCompleted() => Mark("c");
        public void Dispose() => Mark("d");
    }

    public static void Run()
    {
        var trace = new List<string>();
        var host = new ModuleHost((stage, ex) => throw new Exception("logger unavailable"));
        host.Add<Probe>(() => throw new Exception("constructor"));
        host.Add(() => new Probe(trace, "a"));
        host.Add(() => new Probe(trace, "b", "p"));
        host.Add(() => new Probe(trace, "c", "i"));
        host.Add(() => new Probe(trace, "d", "c"));
        host.Add(() => new Probe(trace, "e", "d"));
        host.Add(() => new Probe(trace, "f"));
        host.Prepare();
        host.Prepare();
        host.Complete();
        host.Initialize();
        host.Complete();
        if (host.Active != 3 || host.Failures != 4) throw new Exception("Bad startup");
        host.Dispose();
        host.Dispose();
        host.Complete();
        const string expected = "ap bp bd cp dp ep fp ai ci cd di ei fi ac dc dd ec fc fd ed ad";
        if (host.Active != 0 || host.Failures != 5 || string.Join(" ", trace) != expected)
            throw new Exception(string.Join(" ", trace));
    }
}
