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

using System.Diagnostics;
using System.IO.Compression;
using System.Text;

using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Serilog;
using Serilog.Events;
using Serilog.Templates;
using Serilog.Templates.Themes;

using NKK;
using NKK.FileServices;
using NKK.Components;

#if DEBUG
using Tailwind;
#endif

var allPostsRoot = Utils.CONFIG_ROOT.GetDirectories("Posts")[0];
var splashesTxt = Utils.CONFIG_ROOT.GetFiles("splashes.txt")[0];

var builder = WebApplication.CreateBuilder(new WebApplicationOptions() {
	Args = args,
	WebRootPath = "public"
});

// this could be cool https://github.com/serilog-contrib/serilog-enrichers-clientinfo
Log.Logger = new LoggerConfiguration()
	// .MinimumLevel.Debug()
	.MinimumLevel.Information()
	.MinimumLevel.Override("NKK", LogEventLevel.Debug)
	// .MinimumLevel.Override("NKK.FileServices.PostWatcher", LogEventLevel.Information)
	.MinimumLevel.Override("Microsoft.AspNetCore.Hosting", LogEventLevel.Warning)
	.MinimumLevel.Override("Microsoft.AspNetCore.Mvc", LogEventLevel.Warning)
	.MinimumLevel.Override("Microsoft.AspNetCore.Routing", LogEventLevel.Warning)
	.MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
	.MinimumLevel.Override("Microsoft.AspNetCore.Rewrite.RewriteMiddleware", LogEventLevel.Warning)
	// .MinimumLevel.Override("Tailwind", LogEventLevel.Debug)
	.Enrich.FromLogContext()
	.WriteTo.Console(new ExpressionTemplate(
		"[{@t:s}] [{SourceContext}/{@l:u4}] {@m}\n{@x}",
		theme: TemplateTheme.Code
	))
	.CreateLogger();

builder.Logging.ClearProviders();
builder.Services.AddSerilog();

// Add services to the container.
builder.Services.AddHttpContextAccessor();
builder.Services.AddRazorComponents();
builder.Services.AddResponseCompression(options => {
	options.EnableForHttps = true;
	options.Providers.Add<BrotliCompressionProvider>();
	options.Providers.Add<GzipCompressionProvider>();
	options.MimeTypes = ResponseCompressionDefaults.MimeTypes;
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => {
	options.Level = CompressionLevel.SmallestSize;
});

builder.Services.Configure<GzipCompressionProviderOptions>(options => {
	options.Level = CompressionLevel.SmallestSize;
});

builder.Services.AddSingleton<PostStore>();
builder.Services.Configure<PostWatcherOptions>(opts => {
	opts.AllPostsRoot = allPostsRoot;
});
builder.Services.AddHostedService<PostWatcher>();

builder.Services.AddSingleton<SplashStore>();
builder.Services.Configure<SplashWatcherOptions>(opts => {
	opts.SplashesTxt = splashesTxt;
});
builder.Services.AddHostedService<SplashWatcher>();

builder.Services.AddScoped<HeadAccumulator>();

#if DEBUG
builder.UseTailwindCli();
#endif

var app = builder.Build();

var httpLogger = Log.Logger
	.ForContext("SourceContext", "HTTP");
app.Use(async (context, next) => {
	var watch = new Stopwatch();
	watch.Start();
	try {
		await next(context);
	} finally {
		httpLogger
			.Information("{Host} {Method} {2} {Protocol} by {4} >>> {5} {6} took {TotalMilliseconds:F2}ms",
				context.Request.Host,
				context.Request.Method,
				context.Request.Path + context.Request.QueryString,
				context.Request.Protocol,
				context.Request.Headers.UserAgent[0] ?? "<none>",
				Utils.FormatStatusCode( context.Response.StatusCode ),
				Utils.FormatSize( (long)(context.Response.ContentLength ?? context.Items["nhnd_Content-Length"] ?? -1L) ),
				watch.Elapsed.TotalMilliseconds
			);
		watch.Stop();
	}
});

// The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
if (!app.Environment.IsDevelopment())
	app.UseHsts();

app.UseMiddleware<ExceptionCatchingMiddleware>();
app.UseResponseCompression();
app.Use(async (context, next) => {
	// context.Response.Body is a direct line to the client, so swap it out for
	// our own in-memory stream for now
	Stream responseStream = context.Response.Body;
	using var memoryStream = new MemoryStream();
	context.Response.Body = memoryStream;
	
	// let downstream render the response & write to our stream
	await next(context);
	
	if (context.Response.ContentType != null) {
		var type = context.Response.ContentType;
		Func<String, String> optimizer;

		if (type.StartsWith("text/html"))
			optimizer = Utils.OptimizeHtml;
		else if (type.StartsWith("image/svg") || type.Contains("xml"))
			optimizer = Utils.OptimizeXml;
		else
			goto CantOptimize; // not optimizing whatever this is, do nothing!
		
		memoryStream.Position = 0;
		String html = await new StreamReader(memoryStream).ReadToEndAsync();
		String minified = optimizer(html);
		var res = Encoding.UTF8.GetBytes(minified);
		
		// WE SHOULD NOT DO THIS HERE, THIS IS THE UNCOMPRESSED SIZE
		// (before UseResponseCompression)
		context.Response.ContentLength = res.Length;
		context.Items["nhnd_Content-Length"] = res.LongLength; 
		await responseStream.WriteAsync(res);
		context.Response.Body = responseStream;
		return;
	}

	CantOptimize: {
		// oops my bad gangalang
		// ok now put it back
		memoryStream.Position = 0;
		await memoryStream.CopyToAsync(responseStream);
		context.Response.Body = responseStream;
	}
});

// migration: rename /sayings to /blog
app.UseRewriter(new RewriteOptions()
	.AddRedirect("^sayings/(.*)", "blog/$1", 308));

app.UseRouting();
app.UseAntiforgery();

var postValidAccompanyingTypes = new FileExtensionContentTypeProvider(
	Utils.ServableFileTypes.ToDictionary(kv => kv.Key, kv => kv.Value.Mime)
);

Action<StaticFileResponseContext> set_nhndContentLength = (context) => 
	context.Context.Items["nhnd_Content-Length"] = context.File.Length;

app.UseStaticFiles(new StaticFileOptions {
	OnPrepareResponse = set_nhndContentLength,
});
app.UseStaticFiles(new StaticFileOptions {
	FileProvider = new PhysicalFileProvider(Path.Combine(allPostsRoot.FullName, BlogMeta.PathFragment)),
	RequestPath = "/blog",
	ServeUnknownFileTypes = false,
	ContentTypeProvider = postValidAccompanyingTypes,
	OnPrepareResponse = set_nhndContentLength,
});
app.UseStaticFiles(new StaticFileOptions {
	FileProvider = new PhysicalFileProvider(Path.Combine(allPostsRoot.FullName, ArtifactMeta.PathFragment)),
	RequestPath = "/museum",
	ServeUnknownFileTypes = false,
	ContentTypeProvider = postValidAccompanyingTypes,
	OnPrepareResponse = set_nhndContentLength,
});

// this wraps the last mapper-thing ALWAYS to intercept 404s after all resolutions fail
app.Use(async (context, next) => {
	await next(context);
	// already running handler?
	if ((bool?)context.Items[ExceptionCatchingMiddleware.Name_ItemTriggered] == true)
		return;
	
	// hand off to handler
	if (context.Response.StatusCode == 404)
		throw new StatusCodeException(404);
});

app.MapRazorComponents<App>();

app.Run();