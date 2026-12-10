#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RoslynGuardAnalyzer.Services;

/// <summary>
/// Queue for background tasks to be processed asynchronously.
/// Supports priority levels and task scheduling.
/// </summary>
public sealed class BackgroundTaskQueue
{
    /// <summary>
    /// Represents a background task to be processed.
    /// </summary>
    public sealed class BackgroundTask
    {
        /// <summary>
        /// Unique identifier for the task.
        /// </summary>
        public required string Id { get; init; }
        /// <summary>
        /// The work to be performed as a function that takes a cancellation token and returns a task.
        /// </summary>
        public required Func<CancellationToken, Task> Work { get; init; }
        /// <summary>
        /// The priority of the task. Higher values indicate higher priority.
        /// </summary>
        public int Priority { get; init; } = 0; // Higher = higher priority
        /// <summary>
        /// The date and time when the task was enqueued.
        /// </summary>
        public DateTime EnqueuedAt { get; init; } = DateTime.UtcNow;
    }

    private const int InitialSemaphoreCount = 0;
    private readonly object _sync = new();
    // Min-heap keyed by (-priority, sequence): highest priority first, FIFO among equal priorities.
    private readonly PriorityQueue<BackgroundTask, (long NegatedPriority, long Sequence)> _queue = new();
    // Invariant: available permits equal the number of tasks in _queue (both guarded by _sync).
    private readonly SemaphoreSlim _semaphore = new(InitialSemaphoreCount);
    private long _nextSequence;
    private volatile bool _isRunning;

    /// <summary>
    /// Enqueues a background task.
    /// </summary>
    /// <param name="work">The work to be performed as a function that takes a cancellation token and returns a task.</param>
    /// <param name="priority">The priority of the task. Higher values indicate higher priority. Default is 0.</param>
    /// <returns>The unique identifier of the enqueued task.</returns>
    /// <exception cref="ArgumentNullException">Thrown when work is null.</exception>
    public string EnqueueTask(Func<CancellationToken, Task> work, int priority = 0)
    {
        if (work is null)
            throw new ArgumentNullException(nameof(work));

        var task = new BackgroundTask
        {
            Id = Guid.NewGuid().ToString(),
            Work = work,
            Priority = priority
        };

        lock (_sync)
        {
            _queue.Enqueue(task, (-(long)priority, _nextSequence++));
            _semaphore.Release();
        }

        return task.Id;
    }

    /// <summary>
    /// Waits for and removes the next background task to process, in priority order (FIFO among equal priorities).
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests while waiting for a task.</param>
    /// <returns>The dequeued background task. Never null.</returns>
    /// <exception cref="OperationCanceledException">Thrown when cancellationToken is cancelled before a task becomes available.</exception>
    public async Task<BackgroundTask?> DequeueAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _semaphore.WaitAsync(cancellationToken);

            lock (_sync)
            {
                if (_queue.TryDequeue(out var task, out _))
                    return task;
            }

            // A concurrent Clear() removed the item after its permit was granted; wait for the next one.
        }
    }

    /// <summary>
    /// Gets the number of tasks currently in the queue.
    /// </summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _queue.Count;
            }
        }
    }

    /// <summary>
    /// Removes all pending tasks. Tasks already handed out by DequeueAsync are not affected.
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            _queue.Clear();
            while (_semaphore.Wait(0))
            {
            }
        }
    }

    /// <summary>
    /// Starts processing background tasks.
    /// </summary>
    public void Start()
    {
        _isRunning = true;
    }

    /// <summary>
    /// Stops processing background tasks.
    /// </summary>
    public void Stop()
    {
        _isRunning = false;
    }

    /// <summary>
    /// Checks if the queue is currently running.
    /// </summary>
    public bool IsRunning => _isRunning;
}

/// <summary>
/// Hosted background task processor service.
/// </summary>
public sealed class BackgroundTaskProcessor : IDisposable
{
    private const int ErrorDelayMilliseconds = 1000;
    private const string ErrorProcessingTaskMessage = "Error processing background task {0}: {1}";
    private const string ErrorProcessorMessage = "Error in background task processor: {0}";

    private readonly BackgroundTaskQueue _queue;
    private readonly CancellationTokenSource _cancellationTokenSource;
    private Task? _processingTask;

    /// <summary>
    /// Initializes a new instance of the BackgroundTaskProcessor class.
    /// </summary>
    /// <param name="queue">The background task queue to process tasks from.</param>
    /// <exception cref="ArgumentNullException">Thrown when queue is null.</exception>
    public BackgroundTaskProcessor(BackgroundTaskQueue queue)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _cancellationTokenSource = new CancellationTokenSource();
    }

    /// <summary>
    /// Starts the background task processor.
    /// </summary>
    public void Start()
    {
        if (_processingTask is not null)
            return;

        _queue.Start();
        _processingTask = ProcessQueueAsync(_cancellationTokenSource.Token);
    }

    /// <summary>
    /// Stops the background task processor gracefully.
    /// </summary>
    /// <returns>A task that represents the asynchronous stop operation.</returns>
    public async Task StopAsync()
    {
        _queue.Stop();
        _cancellationTokenSource.Cancel();

        if (_processingTask is not null)
        {
            try
            {
                await _processingTask;
            }
            catch (OperationCanceledException)
            {
                // Expected
            }
        }
    }

    /// <summary>
    /// Processes tasks from the queue continuously.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous processing operation.</returns>
    private async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var task = await _queue.DequeueAsync(cancellationToken);
                if (task is not null)
                {
                    try
                    {
                        await task.Work(cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(string.Format(ErrorProcessingTaskMessage, task.Id, ex.Message));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(string.Format(ErrorProcessorMessage, ex.Message));
                await Task.Delay(ErrorDelayMilliseconds, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Releases the resources used by the BackgroundTaskProcessor.
    /// </summary>
    public void Dispose()
    {
        _cancellationTokenSource?.Dispose();
    }
}
