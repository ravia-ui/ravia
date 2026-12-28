namespace Ravia.Three;

/// <summary>What an action does at the end of its clip.</summary>
public enum AnimationLoop
{
    /// <summary>Plays once (three.js <c>LoopOnce = 2200</c>).</summary>
    Once = 2200,

    /// <summary>Starts over (three.js <c>LoopRepeat = 2201</c>).</summary>
    Repeat = 2201,

    /// <summary>Plays back and forth (three.js <c>LoopPingPong = 2202</c>).</summary>
    PingPong = 2202,
}

/// <summary>How a track gets from one key to the next.</summary>
public enum Interpolation
{
    /// <summary>Holds the value until the next key (three.js <c>InterpolateDiscrete = 2300</c>).</summary>
    Discrete = 2300,

    /// <summary>Straight lines; quaternions take the shortest turn (three.js <c>InterpolateLinear = 2301</c>).</summary>
    Linear = 2301,

    /// <summary>A smooth curve through the keys (three.js <c>InterpolateSmooth = 2302</c>).</summary>
    Smooth = 2302,

    /// <summary>
    /// glTF <c>CUBICSPLINE</c>: every key holds the arriving tangent, the value and the leaving tangent. three.js has it as a
    /// special case of its glTF loader.
    /// </summary>
    CubicSpline = 2400,
}

/// <summary>How an action is combined with the others.</summary>
public enum AnimationBlendMode
{
    /// <summary>A weighted average (three.js <c>NormalAnimationBlendMode = 2500</c>).</summary>
    Normal = 2500,

    /// <summary>Added on top of the others (three.js <c>AdditiveAnimationBlendMode = 2501</c>).</summary>
    Additive = 2501,
}
