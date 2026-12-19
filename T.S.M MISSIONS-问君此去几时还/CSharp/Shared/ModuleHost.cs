using System;
using System.Collections.Generic;

namespace TSM.Runtime
{
    // No dependency on the game. The same lifecycle runs in the fault-injection tests.
    public interface IRuntimeModule : IDisposable
    {
        void PreInitPatching();
        void Initialize();
        void OnLoadCompleted();
    }

    internal sealed class ModuleHost : IDisposable
    {
        private readonly List<IRuntimeModule> modules = new();
        private readonly Action<string, Exception> report;
        private int phase;
        public int Failures { get; private set; }
        public int Active => modules.Count;

        public ModuleHost(Action<string, Exception> reportError) => report = reportError;

        private void Failed(string context, Exception error)
        {
            Failures++;
            try { report(context, error); }
            catch { /* The LuaCs logger can already be gone during shutdown. */ }
        }

        public void Add<T>(Func<T> create) where T : class, IRuntimeModule
        {
            if (phase != 0) throw new InvalidOperationException("Cannot register after startup");
            try { modules.Add(create() ?? throw new InvalidOperationException("Null module")); }
            catch (Exception ex) { Failed(typeof(T).Name + ".ctor", ex); }
        }

        private void Remove(int index)
        {
            var module = modules[index];
            modules.RemoveAt(index);
            try { module.Dispose(); }
            catch (Exception ex) { Failed(module.GetType().Name + ".Dispose", ex); }
        }

        private void Run(int step, string stage, Action<IRuntimeModule> action)
        {
            if (phase >= step) return;
            phase = step;
            for (int i = 0; i < modules.Count;)
            {
                var module = modules[i];
                try { action(module); i++; }
                catch (Exception ex)
                {
                    Failed(module.GetType().Name + "." + stage, ex);
                    Remove(i);
                }
            }
        }

        public void Prepare() => Run(1, "PreInitPatching", m => m.PreInitPatching());
        public void Initialize()
        {
            Prepare();
            Run(2, "Initialize", m => m.Initialize());
        }
        public void Complete()
        {
            Initialize();
            Run(3, "OnLoadCompleted", m => m.OnLoadCompleted());
        }

        public void Dispose()
        {
            phase = 4;
            while (modules.Count != 0) Remove(modules.Count - 1);
        }
    }
}
