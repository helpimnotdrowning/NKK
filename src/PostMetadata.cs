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

using System.Text.RegularExpressions;
using FluentResults;

using static NKK.Utils;

namespace NKK;

public record FileAndType(FileInfo File, AttachmentType AttachmentType);

public record PostId : IComparable {
	public required String Full;
	public required int Numeric;
	public required String Title;
	
	/// <summary>
	///		Parse FullId into a PostId
	/// </summary>
	/// <param name="fullId">
	///		FullId, like [NumericId]-[TitleId]
	///	</param>
	/// <returns>
	///		Result, containing a ReadPostError or PostId
	/// </returns>
	public static Result<PostId> From(String fullId) {
		String[] ids = fullId.Split('-', 2);
		if (ids.Length != 2)
			return Result.Fail(new ReadPostError(ReadPostReason.InvalidNumericId,
				$"ID for post '{fullId}' was malformed", fullId));
		
		if (!Int32.TryParse(ids[0], out int numericId))
			return Result.Fail(new ReadPostError(ReadPostReason.InvalidNumericId,
				$"ID for post '{fullId}' could not be parsed", fullId));
		
		return new PostId {
			Full = fullId,
			Numeric = numericId,
			Title = ids[1],
		};
	}
	
	public Int32 CompareTo(Object? obj) {
		if (obj == null || obj.GetType() != typeof(PostId))
			return 1;
		
		return this.Numeric.CompareTo( ((PostId)obj).Numeric );
	}

	public override String ToString() {
		return this.Full;
	}
}

public interface IPostMeta {
	/// <summary>
	///		Name of directory under CONFIG_ROOT/posts where all posts of this type live
	/// </summary>
	public static abstract String PathFragment { get; }
	/// <summary>
	///		Name of post base Markdown file (ie post.md) under post directory
	/// </summary>
	public static abstract String ContentFilename { get; }
	public static abstract String MetaFilename { get; }
	/// <summary>
	///		Type that maps to all properties of the postfile's meta file
	/// </summary>
	public static abstract Type MetaFileTarget { get; }
	
	/// <summary>
	///		Post directory (contains <see cref="ContentFilename"/> file)
	/// </summary>
	public DirectoryInfo PostDirectory { get; set; }
	/// <summary>
	///		Post ID bundle (parsed from directory name)
	/// </summary>
	public PostId Id { get; set; }
	/// <summary>
	///		Post title (from metadata)
	/// </summary>
	public String Title { get; set; }
	/// <summary>
	///		Post creation date (from metadata)
	/// </summary>
	public DateTime Created { get; set; }
	/// <summary>
	///		PostFile last modified (from filesystem, used for update tracking, NOT
	///		display)
	/// </summary>
	public DateTime PostFileLastModified { get; set; }
	
	/// <summary>
	///		Loads information from deserialized metafile
	/// </summary>
	/// <param name="json">
	///		Object of type <see cref="MetaFileTarget"/>
	/// </param>
	public void LoadJson(dynamic json);
	
	public String GetMarkdown();
}

public record BlogMetaFile {
	public required String Title { get; set; }
	public required String Description { get; set; }
	public required DateTime Created { get; set; }
}

public sealed record BlogMeta : IPostMeta {
	public static String PathFragment => "Blog";
	public static String MetaFilename => "post.meta.json";
	public static String ContentFilename => "post.md";
	public static Type MetaFileTarget => typeof(BlogMetaFile);
	
	public DirectoryInfo PostDirectory { get; set; }
	public PostId Id { get; set; }
	public String Title { get; set; }
	public DateTime Created { get; set; }
	public DateTime PostFileLastModified { get; set; }
	
	public String Description { get; set; }
	
	public void LoadJson(dynamic json) {
		this.Title = json.Title;
		this.Description = json.Description;
		this.Created = json.Created;
	}
	
	public String GetMarkdown() {
		return GetPostData(this).Value.MarkdownContent;
	}
}

public record ArtifactSocialMediaLinks {
	public IList<String>? Twitter {
		get;
		// first twttr post has an id of 20 (two characters, and the length only grows
		// see: https://x.com/jack/status/20
		set => field = CheckPostIds(value, "Twitter", "^[0-9]{2,}$");
	}
	
	public IList<String>? Pixiv {
		get;
		// first pixiv post has an id of 20 (two characters, and the length only grows
		// see: https://dic.pixiv.net/en/a/pixiv%27s%20Oldest%20Drawing
		set => field = CheckPostIds(value, "Pixiv", "^[0-9]{2,}$");
	}
	
	public IList<String>? YouTube {
		get;
		// will probably be 11 characters for the rest of time
		// thanks, tom: https://www.youtube.com/watch?v=gocwRvLhDf8
		set => field = CheckPostIds(value, "YouTube", "^[0-9a-zA-Z_-]{11}$");
	}
	
	public IList<String>? Bluesky {
		get;
		// bsky needs both your handle/did AND post id to properly link, so this isn't
		// really an atomic post id like you would think...
		// matches <handle>/post/<post id>, where <handle> is either a did:plc, a
		// did:web, or a domain name
		set => field = CheckPostIds(value, "Bluesky", @"(?:(?:did:plc:[a-z0-9]{24})|(?:did:web:)?(?:[a-zA-Z0-9\-\.]+))\/post\/[a-z0-9]{13}");
	}
	
	private static IList<String>? CheckPostIds(IList<String>? idList, String siteName, String regex) {
		String? badId = null;
		
		if (idList == null)
			return idList;
		
		if (idList.Any(id => {
			badId = id;
			return String.IsNullOrWhiteSpace(id) || !Regex.IsMatch(id, regex);
		})) {
			throw new ArgumentException($"Invalid {siteName} post ID \"{badId}\"");
		}
		
		return idList;
	}
}

public record ArtifactMetaFile {
	public required String Title { get; set; }
	public required DateTime Created { get; set; }
	public String[] Tags { get; set; }
	public ArtifactSocialMediaLinks Links { get; set; }
	public IEnumerable<String>? Media { get; set; }
	public IEnumerable<String>? Attachments { get; set; }
}

public sealed record ArtifactMeta : IPostMeta {
	public static String PathFragment => "Museum";
	public static String MetaFilename => "artifact.meta.json";
	public static String ContentFilename => "artifact.md";
	public static Type MetaFileTarget => typeof(ArtifactMetaFile);

	public DirectoryInfo PostDirectory { get; set; }

	public PostId Id { get; set; }
	public String Title { get; set; }
	public DateTime Created { get; set; }
	public DateTime PostFileLastModified { get; set; }
	
	public IList<String> Tags { get; set; }
	public ArtifactSocialMediaLinks Links { get; set; }
	public IEnumerable<FileAndType> Media { get; set; }
	public IEnumerable<FileAndType> Attachments { get; set; }

	private record EntryFileTuple(String Entry, FileInfo File);

	public void LoadJson(dynamic json) {
		ArtifactMetaFile metafile = (ArtifactMetaFile)json;

		this.Title = metafile.Title;
		this.Created = metafile.Created;
		this.Tags = metafile.Tags;
		this.Links = metafile.Links;

		if (metafile.Media != null)
			this.Media = metafile.Media
				.Select(entry => CheckTuple(entry, "Attachment"))
				.Select(ef => new { Entry = ef.Entry, Ft = ToFileAndType(ef) })
				.Select(tuple => {
					if (!tuple.Ft.AttachmentType.IsViewable())
						throw new ArgumentException($"Media file is not HtmlViewable: '{tuple.Entry}' for {this.Id}");

					return tuple.Ft;
				});
		else
			this.Media = [];

		if (metafile.Attachments != null)
			this.Attachments = metafile.Attachments
				.Select(entry => CheckTuple(entry, "Attachment"))
				.Select(ToFileAndType);
		else
			this.Attachments = [];

		return;

		EntryFileTuple CheckTuple(String entry, String label) {
			var file = new FileInfo($"{this.PostDirectory}/{entry}");
			
			if (!file.Exists)
				throw new FileNotFoundException($"{label} file does not exist: '{entry}' for {this.Id}");
			
			if (!file.FullName.StartsWith($"{this.PostDirectory.FullName}/"))
				throw new ArgumentException($"{label} file resolves to outside artifact directory: '{file}' for {this.Id}");

			return new ( entry, file );
		}
		
		FileAndType ToFileAndType(EntryFileTuple ef) => new (ef.File, ServableFileTypes[ef.File.Extension].AttachmentType);
	}
	
	public String GetMarkdown() {
		return GetPostData(this).Value.MarkdownContent;
	}
}