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

using Microsoft.Extensions.Options;

namespace NKK.FileServices;

public class SplashWatcherOptions {
	public required FileInfo SplashesTxt { get; set; }
}

public class SplashWatcher(SplashStore splashStore, IOptions<SplashWatcherOptions> options) : FileWatcher(options.Value.SplashesTxt) {
	protected override Task OnWatcherEvent(FileSystemEventArgs? e, CancellationToken token) {
		try {
			var contents = File.ReadLines(options.Value.SplashesTxt.FullName).ToList();
			if (contents.Count == 0 || contents is [""]) {
				this.Logger.Error("splashes file is empty!");
				return Task.CompletedTask;
			}

			this.Logger.Information("Found {Count} splashes", contents.Count);
			splashStore.Set(contents);
		} catch (Exception ex) {
			this.Logger.Error(ex, "error reading splashes file! ignoring...");
		}
		
		return Task.CompletedTask;
	}
}
