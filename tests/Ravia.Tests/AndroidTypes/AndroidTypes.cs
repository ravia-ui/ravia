// The few Android types that AndroidChoreographerDriver uses, as queues that a test runs by hand. They let the desktop tests
// compile and run the driver's own source, because the Android host cannot be referenced from net11.0.
#pragma warning disable IDE0130 // these must have the names of the real ones
namespace Java.Lang
{
    internal interface IRunnable
    {
        void Run();
    }

    internal class Object : IDisposable
    {
        internal bool Disposed { get; private set; }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing) => Disposed = true;
    }

    internal sealed class Runnable(Action run) : Object, IRunnable
    {
        public void Run()
        {
            Xunit.Assert.False(Disposed, "Android would call a disposed object.");
            run();
        }
    }
}

namespace Android.OS
{
    /// <summary>The main thread's queue: what the driver posted, with its delay in milliseconds.</summary>
    internal sealed class Looper
    {
        internal static Looper? MainLooper { get; set; }

        internal List<(Java.Lang.IRunnable Run, long Delay)> Queue { get; } = new(8);

        /// <summary>Takes the first message out and runs it.</summary>
        internal void RunNext()
        {
            Java.Lang.IRunnable next = Queue[0].Run;
            Queue.RemoveAt(0);
            next.Run();
        }
    }

    internal sealed class Handler(Looper looper) : Java.Lang.Object
    {
        public bool Post(Java.Lang.IRunnable run) => PostDelayed(run, 0);

        public bool PostDelayed(Java.Lang.IRunnable run, long delayMillis)
        {
            looper.Queue.Add((run, delayMillis));
            return true;
        }

        public void RemoveCallbacks(Java.Lang.IRunnable run)
        {
            for (int i = looper.Queue.Count - 1; i >= 0; i--)
                if (ReferenceEquals(looper.Queue[i].Run, run)) looper.Queue.RemoveAt(i);
        }
    }
}

namespace Android.Views
{
    /// <summary>Holds frame callbacks until a test delivers a frame. A test that does not deliver one has lost it.</summary>
    internal sealed class Choreographer
    {
        internal interface IFrameCallback
        {
            void DoFrame(long frameTimeNanos);
        }

        internal static Choreographer? Instance { get; set; }

        internal List<(IFrameCallback Callback, long Delay)> Queue { get; } = new(8);

        public void PostFrameCallback(IFrameCallback callback) => PostFrameCallbackDelayed(callback, 0);

        public void PostFrameCallbackDelayed(IFrameCallback callback, long delayMillis) => Queue.Add((callback, delayMillis));

        public void RemoveFrameCallback(IFrameCallback callback)
        {
            for (int i = Queue.Count - 1; i >= 0; i--)
                if (ReferenceEquals(Queue[i].Callback, callback)) Queue.RemoveAt(i);
        }

        /// <summary>One frame: every callback that was posted before it runs once.</summary>
        internal void Deliver(long frameTimeNanos)
        {
            for (int n = Queue.Count; n > 0; n--)
            {
                IFrameCallback next = Queue[0].Callback;
                Queue.RemoveAt(0);
                next.DoFrame(frameTimeNanos);
            }
        }
    }
}
