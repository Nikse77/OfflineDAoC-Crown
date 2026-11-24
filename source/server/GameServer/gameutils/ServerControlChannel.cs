#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OfflineDaoc.ServerChannel
{
    /// <summary>
    /// How a dashboard (any dashboard, also one opened after the server started) asks a running server to stop (owner 2026-11-24).
    /// The server used to be stopped by writing <c>exit</c> on the standard input that the dashboard that started it held, so that dashboard
    /// could not be closed while the server ran. The server now listens on a local named pipe, reachable only by the same Windows user, whose
    /// name comes from the folder the server runs from (two installations on one computer do not meet). One line in, one line out:
    /// <c>exit</c> answers <c>ok</c> and starts the normal shutdown, <c>ping</c> answers <c>pong</c>.
    /// </summary>
    public static class ServerControlChannel
    {
        public const string ExitCommand = "exit";
        public const string PingCommand = "ping";
        public const string Accepted = "ok";
        public const string Alive = "pong";

        private const int ReadTimeoutMilliseconds = 3000;
        private const int ConnectTimeoutMilliseconds = 750;

        /// <summary>The pipe of the server that runs from <paramref name="serverDirectory"/>: the same text for the server and for the dashboard that controls it.</summary>
        public static string PipeNameFor(string serverDirectory)
        {
            string normal = Path.GetFullPath(serverDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normal));
            return "OfflineDaoc.ServerControl." + Convert.ToHexString(hash, 0, 6);
        }

        /// <summary>Sends one command to the server of this folder. Null when no server answers (not running, an older build, still loading, another user).</summary>
        public static async Task<string?> TrySendAsync(string serverDirectory, string command, int timeoutMilliseconds, CancellationToken cancel = default)
        {
            try
            {
                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(timeoutMilliseconds);
                using var pipe = new NamedPipeClientStream(".", PipeNameFor(serverDirectory), PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                // A pipe that does not exist is waited for: a server that is not there (or has no pipe) must not cost the whole timeout.
                await pipe.ConnectAsync(Math.Min(timeoutMilliseconds, ConnectTimeoutMilliseconds), timeout.Token).ConfigureAwait(false);
                var encoding = new UTF8Encoding(false);
                using var writer = new StreamWriter(pipe, encoding, 256, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(pipe, encoding, false, 256, leaveOpen: true);
                await writer.WriteLineAsync(command.AsMemory(), timeout.Token).ConfigureAwait(false);
                return await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return null; }
            catch (TimeoutException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>The server side: answers on its own background thread until it is disposed or the process ends.</summary>
        public sealed class Listener : IDisposable
        {
            private readonly string _pipeName;
            private readonly Action _onExit;
            private readonly CancellationTokenSource _stop = new();
            private readonly Thread _thread;

            /// <param name="serverDirectory">The folder the server runs from.</param>
            /// <param name="onExit">Called once for each <c>exit</c> received, after the client has been answered. It must only ask the server to shut down.</param>
            public Listener(string serverDirectory, Action onExit)
            {
                _pipeName = PipeNameFor(serverDirectory);
                _onExit = onExit;
                _thread = new Thread(Run) { IsBackground = true, Name = "ServerControl" };
                _thread.Start();
            }

            private void Run()
            {
                while (!_stop.IsCancellationRequested)
                {
                    try
                    {
                        using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                            PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                        pipe.WaitForConnectionAsync(_stop.Token).GetAwaiter().GetResult();
                        Serve(pipe);
                    }
                    catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
                    catch (OperationCanceledException) { }
                    catch (IOException) { Thread.Sleep(200); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(1000); } // the name is taken: nothing to serve until it is free
                }
            }

            private void Serve(NamedPipeServerStream pipe)
            {
                var encoding = new UTF8Encoding(false);
                using var reader = new StreamReader(pipe, encoding, false, 256, leaveOpen: true);
                using var writer = new StreamWriter(pipe, encoding, 256, leaveOpen: true) { AutoFlush = true };
                string? line;
                using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    timeout.CancelAfter(ReadTimeoutMilliseconds);
                    line = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
                }

                string command = line?.Trim().ToLowerInvariant() ?? string.Empty;
                writer.WriteLine(command switch { PingCommand => Alive, ExitCommand => Accepted, _ => "unknown" });

                // Closing the pipe at once could drop the answer before the client has read it.
                try { pipe.WaitForPipeDrain(); }
                catch (IOException) { /* the client is gone already */ }

                if (command == ExitCommand)
                    _onExit();
            }

            public void Dispose() => _stop.Cancel();
        }
    }
}
