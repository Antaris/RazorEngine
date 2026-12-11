using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RazorEngine.Templating
{
    /// <summary>
    /// A ResolvePathTemplateManager which watches for changes in the 
    /// filesytem and invalides the corresponding cache entries.
    /// WARNING:
    /// Use this only on AppDomains you recycle regularly, or to
    /// improve the debugging experience.
    /// Never use this in production without any recycle strategy.
    /// </summary>
    public sealed class WatchingResolvePathTemplateManager : ITemplateManager, IDisposable
    {
        private readonly ResolvePathTemplateManager inner;
        private readonly InvalidatingCachingProvider cache;
        private readonly ConcurrentQueue<FileSystemEventArgs> queue = new ConcurrentQueue<FileSystemEventArgs>();
        private readonly List<FileSystemWatcher> watchers;
        private readonly CancellationTokenSource cancelToken = new CancellationTokenSource();
        //private readonly Task queueListenerTask;
        /// <summary>
        /// Creates a new WatchingResolvePathTemplateManager.
        /// </summary>
        /// <param name="layoutRoot">the folders to watch and look for templates.</param>
        /// <param name="cache">the cache to invalidate</param>
        public WatchingResolvePathTemplateManager(IEnumerable<string> layoutRoot, InvalidatingCachingProvider cache)
        {
            this.cache = cache;
            var list = new ReadOnlyCollection<string>(new List<string>(layoutRoot));
            inner = new ResolvePathTemplateManager(list);
            watchers = list.Select(path =>
            {
                var watcher = new FileSystemWatcher(Path.GetFullPath(path), "*.*");
                watcher.EnableRaisingEvents = true;
                watcher.IncludeSubdirectories = true;
                watcher.Changed += watcher_Changed;
                watcher.Created += watcher_Changed;
                watcher.Deleted += watcher_Changed;
                watcher.Renamed += watcher_Renamed;
                return watcher;
            }).ToList();
            //queueListenerTask = StartQueue();
        }

        //private async Task StartQueue()
        //{
        //    while (!cancelToken.Token.IsCancellationRequested)
        //    {
        //        if (queue.IsEmpty)
        //        {
        //            await Task.Delay(1000);
        //        }
        //        else
        //        {
        //            FileSystemEventArgs item;
        //            List<FileSystemEventArgs> args = new List<FileSystemEventArgs>();
        //            while (queue.TryDequeue(out item))
        //            {
        //                args.Add(item);
        //            }
        //            var keys =
        //                args.Select(e => );
        //            foreach (var key in keys)
        //            {
        //            }
        //        }
        //    }
        //}

        void watcher_Changed(object sender, FileSystemEventArgs e)
        {
            // Mono's FileSystemWatcher reports Name as an absolute path, then builds FullPath
            // by combining the watch root with that absolute name, so FullPath contains the
            // directory twice. The absolute Name is the path the cache was keyed with.
            var fullPath = e.FullPath;
            if (!string.IsNullOrEmpty(e.Name) && Path.IsPathRooted(e.Name))
                fullPath = e.Name;
            cache.InvalidateCache(new FullPathTemplateKey(e.Name, fullPath, ResolveType.Global, null));
            //queue.Enqueue(e);
        }

        void watcher_Renamed(object sender, RenamedEventArgs e)
        {
            // FileSystemEventArgs combines its directory argument with Name to form FullPath.
            // IncludeSubdirectories is true, so Name is already relative to the watch root
            // (for example "sub\file.cshtml"). Pairing that relative name with
            // GetDirectoryName(FullPath) would duplicate the subdirectory.
            var root = ((FileSystemWatcher)sender).Path;
            watcher_Changed(sender, CreateRenameNotification(root, WatcherChangeTypes.Deleted, e.OldName));
            watcher_Changed(sender, CreateRenameNotification(root, WatcherChangeTypes.Created, e.Name));
        }

        /// <summary>
        /// Builds a rename notification whose <see cref="FileSystemEventArgs.FullPath"/> is
        /// <paramref name="watchRoot"/> combined with <paramref name="relativeName"/>.
        /// </summary>
        internal static FileSystemEventArgs CreateRenameNotification(string watchRoot, WatcherChangeTypes changeType, string relativeName)
        {
            return new FileSystemEventArgs(changeType, watchRoot ?? string.Empty, relativeName);
        }

        /// <summary>
        /// Resolve a template.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public ITemplateSource Resolve(ITemplateKey key)
        {
            return inner.Resolve(key);
        }

        /// <summary>
        /// Gets a key for the given template.
        /// </summary>
        /// <param name="name"></param>
        /// <param name="resolveType"></param>
        /// <param name="context"></param>
        /// <returns></returns>
        public ITemplateKey GetKey(string name, ResolveType resolveType, ITemplateKey context)
        {
            return inner.GetKey(name, resolveType, context);
        }

        /// <summary>
        /// Add a dynamic template (throws an exception)
        /// </summary>
        /// <param name="key"></param>
        /// <param name="source"></param>
        public void AddDynamic(ITemplateKey key, ITemplateSource source)
        {
            inner.AddDynamic(key, source);
        }

        private bool isDisposed = false;

        /// <summary>
        /// Dispose the current manager.
        /// </summary>
        public void Dispose()
        {
            if (!isDisposed)
            {
                cancelToken.Cancel();
                foreach (var watcher in watchers)
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
                cancelToken.Dispose();
                //queueListenerTask.Wait(5000);
                isDisposed = true;
            }
        }
    }
}
