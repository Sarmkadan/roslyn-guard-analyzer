using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using RoslynGuardAnalyzer.Services;

namespace RoslynGuardAnalyzer.Tests;

public class BackgroundTaskQueueTests
{
    [Fact]
    public void EnqueueTask_ShouldAddItem_AndReturnId()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();

        // Act
        var id = queue.EnqueueTask(ct => Task.CompletedTask);

        // Assert
        Assert.NotNull(id);
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void EnqueueTask_ShouldThrow_WhenWorkIsNull()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => queue.EnqueueTask(null!));
    }

    [Fact]
    public async Task DequeueAsync_ShouldRespectPriority()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        queue.EnqueueTask(ct => Task.CompletedTask, priority: 1);
        queue.EnqueueTask(ct => Task.CompletedTask, priority: 10);
        queue.EnqueueTask(ct => Task.CompletedTask, priority: 5);

        // Act
        var task1 = await queue.DequeueAsync(CancellationToken.None);
        var task2 = await queue.DequeueAsync(CancellationToken.None);
        var task3 = await queue.DequeueAsync(CancellationToken.None);

        // Assert
        Assert.Equal(10, task1!.Priority);
        Assert.Equal(5, task2!.Priority);
        Assert.Equal(1, task3!.Priority);
    }

    [Fact]
    public async Task DequeueAsync_ShouldFifoWithinSamePriority()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        var first = queue.EnqueueTask(ct => Task.CompletedTask, priority: 5);
        var second = queue.EnqueueTask(ct => Task.CompletedTask, priority: 5);
        var third = queue.EnqueueTask(ct => Task.CompletedTask, priority: 5);

        // Act
        var order = new[]
        {
            (await queue.DequeueAsync(CancellationToken.None))!.Id,
            (await queue.DequeueAsync(CancellationToken.None))!.Id,
            (await queue.DequeueAsync(CancellationToken.None))!.Id
        };

        // Assert
        Assert.Equal(new[] { first, second, third }, order);
    }

    [Fact]
    public async Task DequeueAsync_ShouldTimeOut_WhenQueueIsDrained()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        for (int i = 0; i < 5; i++)
        {
            queue.EnqueueTask(ct => Task.CompletedTask);
        }

        for (int i = 0; i < 5; i++)
        {
            await queue.DequeueAsync(CancellationToken.None);
        }

        // Act & Assert
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queue.DequeueAsync(cts.Token));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task DequeueAsync_ShouldTimeOut_AfterClear()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        queue.EnqueueTask(ct => Task.CompletedTask);
        queue.EnqueueTask(ct => Task.CompletedTask);
        queue.Clear();

        // Act & Assert
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queue.DequeueAsync(cts.Token));
    }

    [Fact]
    public async Task DequeueAsync_ConcurrentConsumers_ShouldReceiveDistinctTasks()
    {
        // Arrange
        const int taskCount = 200;
        const int consumerCount = 4;
        const int perConsumer = taskCount / consumerCount;
        var queue = new BackgroundTaskQueue();
        var enqueuedIds = new HashSet<string>();
        for (int i = 0; i < taskCount; i++)
        {
            enqueuedIds.Add(queue.EnqueueTask(ct => Task.CompletedTask, priority: i % 3));
        }

        var received = new ConcurrentBag<string>();

        // Act
        var consumers = Enumerable.Range(0, consumerCount).Select(_ => Task.Run(async () =>
        {
            for (int i = 0; i < perConsumer; i++)
            {
                var task = await queue.DequeueAsync(CancellationToken.None);
                received.Add(task!.Id);
            }
        }));
        await Task.WhenAll(consumers).WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(taskCount, received.Count);
        Assert.Equal(taskCount, received.Distinct().Count());
        Assert.True(enqueuedIds.SetEquals(received));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task BackgroundTaskProcessor_ShouldProcessEnqueuedTask()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        var taskRan = false;

        queue.EnqueueTask(ct =>
        {
            taskRan = true;
            return Task.CompletedTask;
        });

        // Act
        // Use synchronous 'using' because BackgroundTaskProcessor implements IDisposable, not IAsyncDisposable
        using var processor = new BackgroundTaskProcessor(queue);
        processor.Start();

        // Give the processor time to pick up the task
        await Task.Delay(200);

        await processor.StopAsync();

        // Assert
        Assert.True(taskRan);
    }
}
