using System;
using Avalonia;
using Avalonia.Controls;

namespace DungeonMapper.Controls;

// runs a step once per frame the screen draws (TopLevel.RequestAnimationFrame),
// in place of a DispatcherTimer. a 15 ms timer capped animations near 66 steps
// a second and, firing late on Linux, ran them at ~50 while panning (pointer
// driven) ran at the screen's rate (user, Dec 18: zoom 50 fps, pan 80).
// IsRunning stays true until Stop, also when no frame comes (headless tests
// finish an animation by hand).
public sealed class FrameLoop
{
    private readonly Visual _owner;
    private readonly Action _step;
    private int _generation;

    public FrameLoop(Visual owner, Action step) { _owner = owner; _step = step; }

    public bool IsRunning { get; private set; }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        Request(++_generation);
    }

    public void Stop() { IsRunning = false; _generation++; }

    private void Request(int gen)
    {
        // a stop and a new start between two frames must not leave two
        // callbacks in flight, so each callback checks its generation
        TopLevel.GetTopLevel(_owner)?.RequestAnimationFrame(_ =>
        {
            if (!IsRunning || gen != _generation) return;
            _step();
            if (IsRunning && gen == _generation) Request(gen);
        });
    }
}
