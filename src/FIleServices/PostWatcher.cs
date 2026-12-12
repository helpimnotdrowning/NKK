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
using NUglify.Helpers;
using Serilog.Events;

namespace NKK.FileServices;

public class PostWatcherOptions {
	public required DirectoryInfo AllPostsRoot { get; set; }
}

public class PostWatcher(PostStore postStore, IOptions<PostWatcherOptions> options) : FileWatcher(options.Value.AllPostsRoot) {
	protected override Task OnWatcherEvent(FileSystemEventArgs? e, CancellationToken token) {
		if (e != null && this.Logger.IsEnabled(LogEventLevel.Debug))
			if (e is RenamedEventArgs re)
				this.Logger.Debug("Got FileSystemEvent: File '{OldName}' experienced {ChangeType} (to '{Name}')",
					re.OldName,
					re.ChangeType,
					re.Name );
			else
				this.Logger.Debug("Got FileSystemEvent: File {Name} experienced {ChangeType}",
					e.Name,
					e.ChangeType);
		
		this.UpdateStore<BlogMeta>();
		this.UpdateStore<ArtifactMeta>();
		
		return Task.CompletedTask;
	}
	
	/// <summary>
	///		Scan and update store for corresponding T
	/// </summary>
	/// <typeparam name="T">
	///		Implementor of <see cref="IPostMeta"/>
	/// </typeparam>
	private void UpdateStore<T>() where T : class, IPostMeta, new() {
		// Now That's What I Call Type Safety!
		
		List<String> checkedPosts = [];

		var posts = postStore.GetAll<T>();
		// check on current posts
		posts.ForEach(post => {
			if (Utils.ReadPost<T>(post.PostDirectory).HasResult(out var newPost, out var errs)) {
				// post has been modified?
				// TODO watch for modified attachments aswell
				if (post.PostFileLastModified != newPost.PostFileLastModified) {
					if (this.Logger.IsEnabled(LogEventLevel.Information))
						this.Logger.Information("Updated {0}: {Title} ({Id})",
							typeof(T),
							newPost.Title,
							newPost.Id
						);
					postStore.AddOrUpdate<T>(post.Id, newPost);
				}
				else {
					if (this.Logger.IsEnabled(LogEventLevel.Debug))
						this.Logger.Debug("Skipping {0}: {Title} ({Id})",
							typeof(T),
							newPost.Title,
							newPost.Id
						);
				}

				// please do not change post IDs while live...
				checkedPosts.Add(post.PostDirectory.FullName);
				return;
			}

			var err = errs.Cast<Utils.ReadPostError>().Last();
			this.Logger.Error("Failed to read updated {0} ({Id}), removing from store: {NKK_Reason} ({Message})",
				typeof(T),
				post.Id,
				err.NKK_Reason,
				err.Message);
			postStore.Remove<T>(post.Id);
			checkedPosts.Add(post.PostDirectory.FullName);
		});
		
		// look for new posts
		new DirectoryInfo(Path.Combine(options.Value.AllPostsRoot!.FullName, T.PathFragment)).EnumerateDirectories()
			.Where(d => !checkedPosts.Contains(d.FullName)) // note: this is fine, remember we are per T
			.Select(Utils.ReadPost<T>)
			.ForEach(res => {
				if (res.HasResult(out var post, out var err)) {
					if (this.Logger.IsEnabled(LogEventLevel.Information))
						this.Logger.Information("Added {Name}: {Title} ({Id})",
							typeof(T).Name,
							post.Title,
							post.Id
						);
					postStore.AddOrUpdate(post.Id, post);
				} else {
					var errC = err.Cast<Utils.ReadPostError>().Last();
					this.Logger.Error("Failed to load {0}({Id}) : {NKK_Reason} ({Message})",
						typeof(T),
						errC.Id,
						errC.NKK_Reason,
						errC.Message);
				}
			});
	}
}
