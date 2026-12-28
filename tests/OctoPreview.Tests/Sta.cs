using System;
using System.Threading;

namespace OctoPreview.Tests;

/// <summary>
/// Runs a test body on a single-threaded-apartment thread.
///
/// xUnit hands every test a thread pool thread, which is MTA. Anything that
/// makes a WPF object throws there - the DispatcherTimer inside the hotkey
/// manager, the windows the crops mirror, even SystemParameters on some
/// machines - and the failure reads as an unrelated InvalidOperationException.
/// So the tests that touch WPF run their body here instead, and an assertion
/// that failed on that thread is rethrown on the test's own.
/// </summary>
public static class Sta
{
    public static void Run(Action body)
    {
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { failure = e; }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        // Generous, and deliberately not infinite: a test that deadlocks against
        // the dispatcher should fail the run rather than hang the build for ever.
        if (!thread.Join(TimeSpan.FromMinutes(2)))
            throw new TimeoutException("The STA test body did not finish within two minutes.");

        if (failure is not null)
            throw new AggregateException("The test body failed on the STA thread.", failure);
    }
}
