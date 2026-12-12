/*
	This file is part of NKK.

	NKK is free software: you can redistribute it and/or modify it under the
	terms of the GNU Affero General Public License as published by the Free
	Software Foundation, either version 3 of the License, or (at your option)
	any later version.

	NKK is distributed in the hope that it will be useful, but WITHOUT ANY
	WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
	FOR A PARTICULAR PURPOSE. See the GNU Affero General Public License for
	more details.

	You should have received a copy of the GNU Affero General Public License
	along with NKK. If not, see <http://www.gnu.org/licenses/>.
*/

using System.Threading.Channels;
using Serilog;
using ThrottleDebounce;
using ILogger = Serilog.ILogger;

namespace NKK.FileServices;

public abstract class FileWatcher : BackgroundService {
	protected readonly ILogger Logger;
	private readonly FileSystemInfo _watchPath;
	private readonly Channel<FileSystemEventArgs> _events = Channel.CreateUnbounded<FileSystemEventArgs>();

	protected FileWatcher(FileSystemInfo watchPath) {
		this._watchPath = watchPath;
		this.Logger = Log.ForContext("SourceContext", this.GetType().Name);
	}

	/// <summary>
	///		Function to be called (1) on watcher init, and (2) on any FileSystemWatcher
	///		file <i>modification</i> event (iow, not file accesses).
	/// </summary>
	/// <param name="e">
	///		FileSystemEventArgs from FileSystemWatcher, may potentially be child class
	///		RenamedEventArgs. On the first call (init), this will be null. Otherwise, it
	///		should always be defined. 
	///	</param>
	/// <param name="token">
	///		Cancellation token
	///	</param>
	/// <returns>
	///		Task
	/// </returns>
	protected abstract Task OnWatcherEvent(FileSystemEventArgs? e, CancellationToken token);

	protected override async Task ExecuteAsync(CancellationToken token) {
		// only directories!! watch parent in case of (watchPath is FileInfo)
		var dir = this._watchPath is DirectoryInfo d
			? d.FullName
			: ((FileInfo)this._watchPath).DirectoryName!;
		var filter = this._watchPath is FileInfo f
			? f.Name
			: "*";

		using var debounced = Debouncer.Debounce<FileSystemEventArgs>(
			e => { this._events.Writer.TryWrite(e); },
			TimeSpan.FromSeconds(1),
			leading: false,
			trailing: true
		);

		using var watcher = new FileSystemWatcher(dir, filter);

		watcher.NotifyFilter = NotifyFilters.Attributes
			| NotifyFilters.CreationTime
			| NotifyFilters.DirectoryName
			| NotifyFilters.FileName
			| NotifyFilters.LastWrite
			| NotifyFilters.Security
			| NotifyFilters.Size;
		watcher.IncludeSubdirectories = true;

		// this MIGHT not be okay ....?
		FileSystemEventHandler handler = (_, e) => debounced.Invoke(e);
		watcher.Changed += handler;
		watcher.Created += handler;
		watcher.Deleted += handler;
		watcher.Renamed += (sender, e) => this._events.Writer.TryWrite(e);
		watcher.Error += (sender, e) => {
			this.Logger.Error(e.GetException(), "Unexpected error!");
		};
		// watcher.Disposed += (_, _) => {
		// 	this.Logger.Error("oops threw the watcher away :/");
		// };
		
		watcher.EnableRaisingEvents = true;
		
		await this.OnWatcherEvent(null, token);
		
		await foreach (var e in this._events.Reader.ReadAllAsync(token)) {
			try {
				await this.OnWatcherEvent(e, token);
			} catch (Exception ex) when (ex is not OperationCanceledException) {
				this.Logger.Error(ex, "Unexpected error!");
			}
		}
	}
}
