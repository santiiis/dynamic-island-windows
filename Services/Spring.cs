namespace DynamicIsland.Services;

/// <summary>
/// A damped spring (stiffness, damping, mass) moved by the exact solution of its equation over each frame: the same
/// path at 60, 144 or 30 frames a second. A new target keeps the speed it has, so a change of mind halfway (the cursor
/// back on the island, a message arriving mid-move) carries on smoothly instead of starting over.
/// </summary>
public sealed class Spring
{
    public double Value;
    public double Velocity;
    public double Target;
    public double Stiffness = 300;
    public double Damping = 26;
    public double Mass = 1;

    /// <summary>
    /// How close counts as there, in the value's own units: what is left of the swing (distance and speed together)
    /// must be smaller than this. Pixels by default; a scale needs <see cref="MotionSpec.Scale"/>, or a small squash
    /// would count as there before it began.
    /// </summary>
    public double Precision = MotionSpec.Px;

    // a target given with a delay: until the delay is over, the spring keeps going to the one before
    private double _hold, _heldTarget;

    public Spring(double value)
    {
        Value = Target = value;
    }

    public Spring(double value, MotionSpec.Preset preset, double precision = MotionSpec.Px) : this(value)
    {
        Use(preset);
        Precision = precision;
    }

    public void Use(MotionSpec.Preset p)
    {
        Stiffness = p.Stiffness;
        Damping = p.Damping;
        Mass = p.Mass;
    }

    /// <summary>A new target the spring sets off for only <paramref name="delay"/> seconds from now (0: at once).</summary>
    public void To(double target, double delay = 0)
    {
        if (delay > 0)
        {
            if (target == Target) return;
            if (_hold <= 0) _heldTarget = Target;
            _hold = delay;
        }
        else _hold = 0;
        Target = target;
    }

    public bool IsSettled
    {
        get
        {
            if (_hold > 0) return false;
            double x = Value - Target;
            double w = Stiffness > 0 && Mass > 0 ? Math.Sqrt(Stiffness / Mass) : 1;
            double v = Velocity / w;   // the speed as the distance it would still carry the value
            return x * x + v * v < Precision * Precision;
        }
    }

    /// <summary>One frame: dt is cut to <see cref="MotionSpec.MaxStep"/>, so after a hitch the move goes on instead of jumping ahead.</summary>
    public void Step(double dt)
    {
        if (!(dt > 0)) return;
        dt = Math.Min(dt, MotionSpec.MaxStep);
        if (_hold > 0)
        {
            double first = Math.Min(dt, _hold);
            Advance(first, _heldTarget);
            _hold -= first;
            dt -= first;
            if (_hold > 0) return;
        }
        Advance(dt, Target);
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
        }
    }

    private void Advance(double dt, double target)
    {
        if (dt <= 0) return;
        double m = Mass > 0 ? Mass : 1, k = Math.Max(0, Stiffness), c = Math.Max(0, Damping);
        double x0 = Value - target, v0 = Velocity, x, v;
        if (k <= 0)
        {
            // friction only
            double f = c / m, e = Math.Exp(-f * dt);
            x = f > 0 ? x0 + v0 * (1 - e) / f : x0 + v0 * dt;
            v = v0 * e;
        }
        else
        {
            double w0 = Math.Sqrt(k / m), z = c / (2 * Math.Sqrt(k * m));
            if (z < 0.999)
            {
                double a = z * w0, wd = w0 * Math.Sqrt(1 - z * z), e = Math.Exp(-a * dt), cos = Math.Cos(wd * dt), sin = Math.Sin(wd * dt);
                x = e * (x0 * cos + (v0 + a * x0) / wd * sin);
                v = e * (v0 * cos - (a * v0 + w0 * w0 * x0) / wd * sin);
            }
            else if (z <= 1.001)
            {
                double e = Math.Exp(-w0 * dt), b = v0 + w0 * x0;
                x = (x0 + b * dt) * e;
                v = (v0 - w0 * b * dt) * e;
            }
            else
            {
                double s = w0 * Math.Sqrt(z * z - 1), r1 = -z * w0 + s, r2 = -z * w0 - s;
                double c2 = (v0 - r1 * x0) / (r2 - r1), c1 = x0 - c2, e1 = Math.Exp(r1 * dt), e2 = Math.Exp(r2 * dt);
                x = c1 * e1 + c2 * e2;
                v = r1 * c1 * e1 + r2 * c2 * e2;
            }
        }
        Value = target + x;
        Velocity = v;
    }

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
        _hold = 0;
    }
}
