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

#pragma warning disable BL0006

using System.Text;
using System.Text.Json;

using FluentResults;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using NUglify;
using NUglify.Html;
using Serilog;

using static Microsoft.AspNetCore.WebUtilities.ReasonPhrases;

namespace NKK;

[Flags]
public enum AttachmentType {
	Image = 1,
	Video = 2,
	HtmlViewable = Image | Video,
	Generic = 4
}

public record MimeAndType(String Mime, AttachmentType AttachmentType);

public static class Utils {
	public static readonly DirectoryInfo CONFIG_ROOT = new (Environment.GetEnvironmentVariable("NKK_CONFIG_ROOT")
		?? throw new ArgumentException("$env:NKK_CONFIG_ROOT is unset!"));
	
	private static readonly HtmlSettings HtmlSettings = new() {
		RemoveComments = false,
		RemoveOptionalTags = false,
		RemoveInvalidClosingTags = false,
		RemoveEmptyAttributes = false,
		RemoveScriptStyleTypeAttribute = false,
		ShortBooleanAttribute = false,
		IsFragmentOnly = true,
		MinifyJs = false,
		MinifyJsAttributes = false,
		MinifyCss = false,
		MinifyCssAttributes = false,
	};

	private static readonly HtmlSettings XmlSettings = new() {
		AttributesCaseSensitive = false,
		TagsCaseSensitive = true,
		CollapseWhitespaces = true,
		RemoveComments = false,
		RemoveOptionalTags = false,
		RemoveInvalidClosingTags = false,
		RemoveEmptyAttributes = false,
		RemoveAttributeQuotes = false,
		DecodeEntityCharacters = false,
		AttributeQuoteChar = '"',
		RemoveScriptStyleTypeAttribute = false,
		ShortBooleanAttribute = false,
		IsFragmentOnly = true,
		MinifyJs = false,
		MinifyJsAttributes = false,
		MinifyCss = false,
		MinifyCssAttributes = false,
	};

	private static readonly JsonSerializerOptions JsonSettings = new () {
		AllowTrailingCommas = true,
		AllowOutOfOrderMetadataProperties = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	public static readonly Dictionary<String, MimeAndType> ServableFileTypes = new(StringComparer.OrdinalIgnoreCase) {
		{ ".png", new("image/png", AttachmentType.Image) },
		{ ".jpg", new("image/jpeg", AttachmentType.Image) },
		{ ".jpeg", new("image/jpeg", AttachmentType.Image) },
		{ ".md", new("text/markdown", AttachmentType.Generic) },
		{ ".webp", new("image/webp", AttachmentType.Image) },
		{ ".gif", new("image/gif", AttachmentType.Image) },
		{ ".mp4", new("application/mp4", AttachmentType.Video) },
		{ ".pdf", new("application/pdf", AttachmentType.Generic) },
		{ ".odp", new("application/vnd.oasis.opendocument.presentation", AttachmentType.Generic) }
	};
	
	public static String OptimizeHtml(String html) {
		return Uglify.Html(html, HtmlSettings).Code ?? String.Empty;
	}

	public static String OptimizeXml(String html) {
		return Uglify.Html(html, XmlSettings).Code ?? String.Empty;
	}
	
	public enum ReadPostReason {
		/// <summary>
		///		Used when the post file is missing
		/// </summary>
		NoPost,
		/// <summary>
		///		Used when the postfile meta cannot be deserialized
		/// </summary>
		MetaFileDeserialize,
		/// <summary>
		///		Used when numeric portion of ID is invalid
		///		TODO: handle invalid TitleID
		/// </summary>
		InvalidNumericId,
		/// <summary>
		///		Used for unhandled exceptions in parsing
		/// </summary>
		Unknown,
	}
	
	public class ReadPostError(ReadPostReason NKK_Reason, String message, String fullId) : FluentResults.IError {
		public ReadPostReason NKK_Reason { get; } = NKK_Reason;
		public String Id = fullId;
		public String Message { get; } = message;
		public Dictionary<String, Object> Metadata { get; } = new();
		public List<IError> Reasons { get; } = [];
	}
	
	public struct PostData {
		public String JsonString { get; init; }
		public String MarkdownContent { get; init; }
	}
	
	/// <summary>
	///		Read post data (JSON and Markdown) for a given post directory
	/// </summary>
	/// <param name="postDirectory">
	///		Post directory, containing a <see cref="IPostMeta.ContentFilename"/>.
	/// </param>
	/// <returns>
	///		Result containing either a complete <see cref="PostData"/>, or a
	///		<see cref="ReadPostError"/>
	/// </returns>
	public static Result<PostData> GetPostData<T>(DirectoryInfo postDirectory) where T : IPostMeta {
		String postId = postDirectory.Name;

		String meta;
		String content;
		
		try {
			meta = new StreamReader(Path.Combine(postDirectory.FullName, T.MetaFilename), Encoding.UTF8).ReadToEnd();
		} catch (Exception e) {
			return Result.Fail(new ReadPostError(ReadPostReason.MetaFileDeserialize, 
				$"Failed to read {T.PathFragment} post metadata for '{postId}': {e.Message}", postId));
		}
		
		try {
			content = new StreamReader(Path.Combine(postDirectory.FullName,T.ContentFilename), Encoding.UTF8).ReadToEnd();
		} catch (Exception e) {
			return Result.Fail(new ReadPostError(ReadPostReason.MetaFileDeserialize, 
				$"Failed to read {T.PathFragment} post content for '{postId}': {e.Message}", postId));
		}

		return new PostData {
			JsonString = meta,
			MarkdownContent = content,
		};
	}

	/// <summary>
	///		Read post data (metadata and Markdown) for a given post. Wrapper for GetPostData
	///		when you already have a complete (though not necessarily valid) meta.
	/// </summary>
	/// <param name="postMeta">
	///		Potentially valid <see cref="IPostMeta"/>
	/// </param>
	/// <returns>
	///		Result containing either a complete <see cref="PostData"/>, or a
	///		<see cref="ReadPostError"/>
	/// </returns>
	public static Result<PostData> GetPostData<T>(T postMeta) where T : IPostMeta {
		return GetPostData<T>(postMeta.PostDirectory);
	}

	/// <summary>
	///		Try to read a post at <paramref name="postDirectory"/>
	/// </summary>
	/// <param name="postDirectory">
	///		A directory with a well-formed name (NumericId-TitleId) that contains two
	///		files prefixed with <see cref="T.ContentFilename">[T.ContentFilename]</see>.md
	///		and <see cref="T.ContentFilename">[T.ContentFilename]</see>.meta.json
	/// </param>
	/// <typeparam name="T">
	///		Concrete implementor of <see cref="IPostMeta"/>.
	///		<see cref="T.MetaFileTarget">T's MetaFileTarget</see> must represent
	///		every object in the metadata.
	/// </typeparam>
	/// <returns>
	///		A <see cref="Result"/>, where all possible errors are
	///		<see cref="ReadPostError"/>s, broadly described by the
	///		<see cref="ReadPostError.NKK_Reason"/> and possibly (but not always) further
	///		described by the <see cref="ReadPostError.Message"/> (Messages are subject to
	///		change).
	/// </returns>
	public static Result<T> ReadPost<T>(DirectoryInfo postDirectory) where T : class, IPostMeta, new() {
		String postId = postDirectory.Name;
		
		try {
			// try to find post files
			var hasMetaFile = postDirectory
				.EnumerateFiles(T.MetaFilename)
				.Any();

			if (!hasMetaFile)
				return Result.Fail(new ReadPostError(ReadPostReason.NoPost,
					$"{T.PathFragment} post '{postId}' is missing its {T.MetaFilename} file", postId));

			var maybeContentFile = postDirectory
				.EnumerateFiles(T.ContentFilename)
				.ToList();
			
			if (maybeContentFile.Count == 0)
				return Result.Fail(new ReadPostError(ReadPostReason.NoPost,
					$"{T.PathFragment} post '{postId}' is missing its {T.ContentFilename} file", postId));
			
			// try to read the post file
			if (!GetPostData<T>(postDirectory).HasResult(out var postData, out var postDataErr))
				return Result.Fail(postDataErr);
			
			// try to create id
			if (!PostId.From(postDirectory.Name).HasResult(out var id, out var idErr))
				return Result.Fail(idErr);
			
			// try to deserialize the metadata
			dynamic? metafile;
			try {
				metafile = JsonSerializer.Deserialize(postData.JsonString, T.MetaFileTarget, JsonSettings);
				if (metafile == null)
					return Result.Fail(new ReadPostError(ReadPostReason.MetaFileDeserialize,
						$"Metafile for {T.PathFragment} post '{postId} was null", id.Full));
			} catch (Exception e) {
				return Result.Fail(new ReadPostError(ReadPostReason.MetaFileDeserialize,
					$"Failed to parse metafile for {T.PathFragment} post '{postId}': {e.Message}", id.Full));
			}
			
			T metadata = new T {
				PostDirectory = postDirectory,
				PostFileLastModified = maybeContentFile.First().LastWriteTimeUtc,
				Id = id,
			};
			
			metadata.LoadJson(metafile);
			
			return metadata;
		} catch (Exception e) {
			Log.Error(e, "uh oh!");
			return Result.Fail(new ReadPostError(ReadPostReason.Unknown, 
				$"Failed to read post '{postId}' due to an unknown exception: {e.Message}", postDirectory.Name));
			
		}
	}
	
	public static String RESET = "\e[0m";
	public static String BRIGHT_RED = "\e[91m";
	public static String BLACK_ON_RED = "\e[37m\e[41m";
			
	public static String FormatStatusCode(int code) {
		var col = code switch {
			>= 500 => BLACK_ON_RED,
			>= 400 => BRIGHT_RED,
			_ => "",
		};

		return $"{col}{code} ({GetReasonPhrase(code)}){RESET}";
	}

	public static String FormatSize(long size) {
		double dSize = (double)size;
		return size switch {
			>= 1024L * 1024 * 1024 * 1024 => $"{dSize / (1024L * 1024 * 1024 * 1024):F2} TiB",
			>= 1024  * 1024 * 1024 => $"{dSize / (1024 * 1024 * 1024):F2} GiB",
			>= 1024  * 1024 => $"{dSize / (1024 * 1024):F2} MiB",
			>= 1024  => $"{dSize / 1024:F2} KiB",
			_ => $"{size} B",
		};
	}
	
	public static bool IsAbsoluteUrl(String url) {
		return Uri.TryCreate(url, UriKind.Absolute, out _);
	}
	
	#region Extension methods

	extension<T>(IEnumerable<T> enumerable) {
		public T RandomElement() {
			var list = enumerable.ToList();
			int index = (new Random()).Next(0, list.Count);
			return list.ElementAt(index);
		}
	}

	extension(RenderFragment fragment) {
		public String RenderString() {
			StringBuilder builder = new StringBuilder();
			RenderTreeBuilder renderer = new RenderTreeBuilder();
			fragment(renderer);
			
			renderer.GetFrames().Array.ToList()
				.ForEach(f => {
					// this seems like the only types that have actual content?
					// idk tho
					switch (f.FrameType) {
						case RenderTreeFrameType.Markup:
							builder.Append(f.MarkupContent);
							break;
						case RenderTreeFrameType.Text:
							builder.Append(f.TextContent);
							break;
						default:
							break;
					}
				});
			
			return builder.ToString();
		}
	}

	extension<TResult>(Result<TResult> res) {
		public bool HasResult(out TResult val, out IReadOnlyList<IError> err) {
			if (res.IsFailed) {
				val = default!;
				err = res.Errors;
				return false;
			}

			val = res.Value;
			err = [];
			return true;
		}
	}
	
	extension(AttachmentType at) {
		public bool IsViewable() {
			return (at & AttachmentType.HtmlViewable) != 0;
		}
	}

	extension(String str) {
		public int GetJavaHashCode() {
			// java char[] algo
			return str
				.Select(c => (int)c)
				.Aggregate((res, ch) => 31 * res + ch);
		}
	}	
	
	#endregion
}