// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Xml.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Promise;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Fakes;

/// <summary>
/// Runs the script modules of a page without a browser: the language comes from the engine, and what a browser adds to it is here, as far as
/// the scripts use it. Time is the fake clock, a request is answered by the test, and the elements are those of a parsed page, which
/// shows what the scripts write. Only one thread at a time may use it.
/// </summary>
internal sealed class FakeBrowser : IDisposable
{
    private readonly Engine _engine = new();
    private readonly FakeTimeProvider _time = new();
    private readonly List<ITimer> _timers = [];
    private readonly HashSet<int> _openTimers = [];
    private readonly List<string> _errors = [];
    private readonly List<FakeRequest> _requests = [];

    /// <summary>Initializes a new instance of the <see cref="FakeBrowser"/> class.</summary>
    /// <param name="page">The page whose elements the scripts find; null for scripts that use none.</param>
    public FakeBrowser(XDocument? page = null)
    {
        this._engine.SetValue("setTimeout", new Func<JsValue, int, int>(this.SetTimeout));
        this._engine.SetValue("clearTimeout", new Action<JsValue>(this.ClearTimeout));
        this._engine.SetValue("fetch", new Func<string, JsValue, JsValue>(this.Fetch));
        this._engine.SetValue("AbortController", typeof(FakeAbortController));
        this._engine.SetValue("TextDecoder", typeof(FakeTextDecoder));
        this._engine.SetValue("location", new FakeLocation(this));
        this._engine.SetValue("console", new FakeConsole(this._errors));
        if (page is not null)
        {
            this._engine.SetValue("document", new FakeDocument(page));
        }
    }

    /// <summary>Gets every request of the scripts, in order.</summary>
    public IReadOnlyList<FakeRequest> Requests => this._requests;

    /// <summary>Gets what the scripts wrote to the console as an error, in order.</summary>
    public IReadOnlyList<string> Errors => this._errors;

    /// <summary>Gets the number of timers that are still to run.</summary>
    public int OpenTimers => this._openTimers.Count;

    /// <summary>Gets the address that a script went to; null while it stays on the page.</summary>
    public string? WentTo { get; private set; }

    /// <summary>Gives the scripts a function that calls the test.</summary>
    /// <param name="name">The name of the function.</param>
    /// <param name="function">What it does with its text.</param>
    public void Provide(string name, Action<string> function) => this._engine.SetValue(name, function);

    /// <summary>Calls a global function of the scripts.</summary>
    /// <param name="name">The name of the function.</param>
    /// <param name="arguments">Its arguments.</param>
    public void Call(string name, params object[] arguments)
    {
        this._engine.Invoke(name, arguments);
        this._engine.Advanced.ProcessTasks();
    }

    /// <summary>Loads modules and runs the last one, which can import those before it from <c>./name</c>.</summary>
    /// <param name="modules">The name and the code of each module.</param>
    public void Run(params (string Name, string Code)[] modules)
    {
        foreach ((string name, string code) in modules)
        {
            this._engine.Modules.Add("./" + name, code);
        }

        this._engine.Modules.Import("./" + modules[^1].Name);
        this._engine.Advanced.ProcessTasks();
    }

    /// <summary>Moves the clock and runs what is due.</summary>
    /// <param name="milliseconds">The time.</param>
    public void Advance(int milliseconds) => this._time.Advance(TimeSpan.FromMilliseconds(milliseconds));

    /// <inheritdoc/>
    public void Dispose()
    {
        this._timers.ForEach(timer => timer.Dispose());
        this._engine.Dispose();
    }

    private int SetTimeout(JsValue callback, int milliseconds)
    {
        int id = this._timers.Count + 1;
        this._openTimers.Add(id);
        this._timers.Add(this._time.CreateTimer(
            _ =>
            {
                this._openTimers.Remove(id);
                this._engine.Invoke(callback);
                this._engine.Advanced.ProcessTasks();
            },
            null,
            TimeSpan.FromMilliseconds(milliseconds),
            Timeout.InfiniteTimeSpan));
        return id;
    }

    private void ClearTimeout(JsValue id)
    {
        // A browser ignores an id that it did not give, undefined among them.
        if (id.IsNumber())
        {
            this._openTimers.Remove((int)id.AsNumber());
            this._timers[(int)id.AsNumber() - 1].Dispose();
        }
    }

    private JsValue Fetch(string url, JsValue options)
    {
        FakeRequest request = new(this._engine, url, options);
        this._requests.Add(request);
        return request.Response;
    }

    /// <summary>One request of a script. The test gives the head of the answer, then its parts, then its end; the script can end it too.</summary>
    internal sealed class FakeRequest
    {
        private readonly Engine _engine;
        private readonly ManualPromise _head;
        private readonly Queue<byte[]> _parts = [];
        private ManualPromise? _read;
        private string? _failure;

        /// <summary>Initializes a new instance of the <see cref="FakeRequest"/> class.</summary>
        /// <param name="engine">The engine of the script.</param>
        /// <param name="url">The address.</param>
        /// <param name="options">The options that the script gave.</param>
        public FakeRequest(Engine engine, string url, JsValue options)
        {
            this._engine = engine;
            this._head = engine.Advanced.RegisterPromise();
            this.Url = url;
            this.Method = options.Get("method").AsString();
            this.ContentType = options.Get("headers").Get("Content-Type").AsString();
            this.Body = options.Get("body").AsString();
            ((FakeAbortSignal)options.Get("signal").ToObject()!).Aborted = () => this.Fail("AbortError");
        }

        /// <summary>Gets the address.</summary>
        public string Url { get; }

        /// <summary>Gets the method.</summary>
        public string Method { get; }

        /// <summary>Gets the content type of the body.</summary>
        public string ContentType { get; }

        /// <summary>Gets the body.</summary>
        public string Body { get; }

        /// <summary>Gets a value indicating whether neither side has ended the request.</summary>
        public bool IsOpen { get => !field && this._failure is null; private set; }

        /// <summary>Gets the promise of the answer.</summary>
        internal JsValue Response => this._head.Promise;

        /// <summary>Gives the head of the answer; its body follows in parts.</summary>
        /// <param name="status">The status code.</param>
        public void Answer(int status = 200)
        {
            JsObject response = new(this._engine);
            response.Set("status", status);
            response.Set("ok", status is >= 200 and < 300);
            response.Set("body", JsValue.FromObject(this._engine, new FakeBody(this)));
            this._head.Resolve(response);
            this._engine.Advanced.ProcessTasks();
        }

        /// <summary>Gives one part of the body.</summary>
        /// <param name="text">The text, sent as UTF-8.</param>
        public void Send(string text) => this.Send(Encoding.UTF8.GetBytes(text));

        /// <summary>Gives one part of the body.</summary>
        /// <param name="part">The bytes.</param>
        public void Send(byte[] part)
        {
            this._parts.Enqueue(part);
            this.Settle();
        }

        /// <summary>Ends the body as the server does.</summary>
        public void End()
        {
            this.IsOpen = true;
            this.Settle();
        }

        /// <summary>Breaks the connection, before or after the head of the answer.</summary>
        public void Break() => this.Fail("TypeError");

        private JsValue Read()
        {
            this._read = this._engine.Advanced.RegisterPromise();
            JsValue result = this._read.Promise;
            this.Settle();
            return result;
        }

        private void Fail(string failure)
        {
            if (this.IsOpen)
            {
                this._failure = failure;
                this._head.Reject(failure);
                this.Settle();
            }
        }

        /// <summary>Settles the open read with the next part, or with the end or the failure of the request when no part is left.</summary>
        private void Settle()
        {
            if (this._read is { } read && (this._parts.Count > 0 || !this.IsOpen))
            {
                this._read = null;
                if (this._failure is not null)
                {
                    read.Reject(this._failure);
                }
                else
                {
                    JsObject result = new(this._engine);
                    bool done = !this._parts.TryDequeue(out byte[]? part);
                    result.Set("done", done);
                    result.Set("value", done ? JsValue.Undefined : this._engine.Intrinsics.Uint8Array.Construct(part!));
                    read.Resolve(result);
                }
            }

            this._engine.Advanced.ProcessTasks();
        }

        /// <summary>The body of an answer and its only reader.</summary>
        /// <param name="request">The request.</param>
        internal sealed class FakeBody(FakeRequest request)
        {
            /// <summary>Gets the reader.</summary>
            /// <returns>The reader.</returns>
            public FakeBody GetReader() => this;

            /// <summary>Waits for the next part.</summary>
            /// <returns>The promise of the part.</returns>
            public JsValue Read() => request.Read();
        }
    }

    /// <summary>Lets a script end a request.</summary>
    internal sealed class FakeAbortController
    {
        /// <summary>Gets what a request takes to be ended.</summary>
        public FakeAbortSignal Signal { get; } = new();

        /// <summary>Ends the request.</summary>
        public void Abort() => this.Signal.Aborted?.Invoke();
    }

    /// <summary>Ties a request to its controller.</summary>
    internal sealed class FakeAbortSignal
    {
        /// <summary>Gets or sets what ends the request; null before a request has the signal.</summary>
        internal Action? Aborted { get; set; }
    }

    /// <summary>Turns UTF-8 into text. Without the option <c>stream</c> each part is a text of its own, so a character that is cut is lost.</summary>
    internal sealed class FakeTextDecoder
    {
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

        /// <summary>Decodes one part.</summary>
        /// <param name="part">The bytes.</param>
        /// <param name="options">The options; null without any.</param>
        /// <returns>The text.</returns>
        public string Decode(JsValue part, JsValue? options = null)
        {
            byte[] bytes = part.AsUint8Array();
            bool flush = options?.Get("stream").AsBoolean() != true;
            char[] text = new char[this._decoder.GetCharCount(bytes, flush)];
            this._decoder.GetChars(bytes, text, flush);
            return new string(text);
        }
    }

    /// <summary>The console of the page.</summary>
    /// <param name="errors">Takes each error.</param>
    internal sealed class FakeConsole(List<string> errors)
    {
        /// <summary>Writes an error.</summary>
        /// <param name="value">What is written.</param>
        public void Error(JsValue value) => errors.Add(value.ToString());
    }

    /// <summary>The address of the page.</summary>
    /// <param name="browser">The browser.</param>
    internal sealed class FakeLocation(FakeBrowser browser)
    {
        /// <summary>Goes to another page.</summary>
        /// <param name="url">The address.</param>
        public void Assign(string url) => browser.WentTo = url;
    }

    /// <summary>The elements of a page.</summary>
    /// <param name="page">The page.</param>
    internal sealed class FakeDocument(XDocument page)
    {
        /// <summary>Finds an element by its id.</summary>
        /// <param name="id">The id.</param>
        /// <returns>The element, or null.</returns>
        public FakeElement? GetElementById(string id) =>
            page.Descendants().SingleOrDefault(e => e.Attribute("id")?.Value == id) is { } element ? new FakeElement(element) : null;

        /// <summary>Finds every element with an attribute; no other selector is known.</summary>
        /// <param name="selector">The name of the attribute in brackets.</param>
        /// <returns>The elements.</returns>
        public FakeElement[] QuerySelectorAll(string selector)
        {
            string attribute = selector.TrimStart('[').TrimEnd(']');
            Assert.Equal("[" + attribute + "]", selector);
            return [.. page.Descendants().Where(e => e.Attribute(attribute) is not null).Select(e => new FakeElement(e))];
        }
    }

    /// <summary>One element of a page. What a script sets stands in the page afterwards.</summary>
    /// <param name="element">The element.</param>
    internal sealed class FakeElement(XElement element)
    {
        /// <summary>Gets or sets the text; markup in it stays text.</summary>
        public string TextContent
        {
            get => element.Value;
            set => element.Value = value;
        }

        /// <summary>Gets or sets a value indicating whether the element is not shown.</summary>
        public bool Hidden
        {
            get => element.Attribute("hidden") is not null;
            set => element.SetAttributeValue("hidden", value ? string.Empty : null);
        }

        /// <summary>Gives the value of an attribute.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The value, or null without the attribute.</returns>
        public string? GetAttribute(string name) => element.Attribute(name)?.Value;
    }
}
