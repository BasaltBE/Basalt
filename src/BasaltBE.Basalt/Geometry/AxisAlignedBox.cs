using System.Numerics;

namespace BasaltBE.Basalt.Geometry;

public readonly record struct AxisAlignedBox {
    public readonly Vector3 Minimum;
    public readonly Vector3 Maximum;

    public Vector3 Center => (Minimum + Maximum) * 0.5f;
    public Vector3 Size => Maximum - Minimum;

    public AxisAlignedBox(Vector3 minimum, Vector3 maximum) {
        if (!Finite(minimum) ||
            minimum.X > maximum.X || minimum.Y > maximum.Y || minimum.Z > maximum.Z)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        if (!Finite(maximum)) throw new ArgumentOutOfRangeException(nameof(maximum));

        Minimum = minimum;
        Maximum = maximum;
    }

    public bool Contains(Vector3 point) =>
        point.X >= Minimum.X && point.X <= Maximum.X &&
        point.Y >= Minimum.Y && point.Y <= Maximum.Y &&
        point.Z >= Minimum.Z && point.Z <= Maximum.Z;

    public bool Contains(AxisAlignedBox other) =>
        other.Minimum.X >= Minimum.X && other.Maximum.X <= Maximum.X &&
        other.Minimum.Y >= Minimum.Y && other.Maximum.Y <= Maximum.Y &&
        other.Minimum.Z >= Minimum.Z && other.Maximum.Z <= Maximum.Z;

    public bool Intersects(AxisAlignedBox other) =>
        Minimum.X <= other.Maximum.X && Maximum.X >= other.Minimum.X &&
        Minimum.Y <= other.Maximum.Y && Maximum.Y >= other.Minimum.Y &&
        Minimum.Z <= other.Maximum.Z && Maximum.Z >= other.Minimum.Z;

    public AxisAlignedBox? Intersection(AxisAlignedBox other) {
        Vector3 minimum = Vector3.Max(Minimum, other.Minimum);
        Vector3 maximum = Vector3.Min(Maximum, other.Maximum);
        if (minimum.X > maximum.X || minimum.Y > maximum.Y || minimum.Z > maximum.Z) return null;

        return new AxisAlignedBox(minimum, maximum);
    }

    public AxisAlignedBox Union(AxisAlignedBox other) => new(
        Vector3.Min(Minimum, other.Minimum),
        Vector3.Max(Maximum, other.Maximum)
    );

    public Vector3 ClosestPoint(Vector3 point) => Vector3.Clamp(point, Minimum, Maximum);

    public float DistanceSquared(Vector3 point) {
        Vector3 difference = point - ClosestPoint(point);
        return Vector3.Dot(difference, difference);
    }

    public AxisAlignedBox Expand(float amount) {
        if (!float.IsFinite(amount) || amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));

        return Expand(new Vector3(amount));
    }

    public AxisAlignedBox Expand(Vector3 amount) {
        if (!Finite(amount) || amount.X < 0 || amount.Y < 0 || amount.Z < 0)
            throw new ArgumentOutOfRangeException(nameof(amount));

        return new AxisAlignedBox(Minimum - amount, Maximum + amount);
    }

    public AxisAlignedBox Translate(Vector3 offset) => new(Minimum + offset, Maximum + offset);

    public bool IntersectsSegment(Vector3 start, Vector3 end, out float fraction, out Vector3 normal) {
        if (!Finite(start)) throw new ArgumentOutOfRangeException(nameof(start));
        if (!Finite(end)) throw new ArgumentOutOfRangeException(nameof(end));

        Vector3 delta = end - start;
        if (!Finite(delta)) throw new ArgumentOutOfRangeException(nameof(end));

        float entry = 0;
        float exit = 1;
        normal = Vector3.Zero;

        if (delta.X == 0) {
            if (start.X < Minimum.X || start.X > Maximum.X) {
                fraction = 0;
                return false;
            }
        } else {
            float inverse = 1 / delta.X;
            float first = (Minimum.X - start.X) * inverse;
            float second = (Maximum.X - start.X) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(delta.X > 0 ? -1 : 1, 0, 0);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                fraction = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        if (delta.Y == 0) {
            if (start.Y < Minimum.Y || start.Y > Maximum.Y) {
                fraction = 0;
                normal = Vector3.Zero;
                return false;
            }
        } else {
            float inverse = 1 / delta.Y;
            float first = (Minimum.Y - start.Y) * inverse;
            float second = (Maximum.Y - start.Y) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(0, delta.Y > 0 ? -1 : 1, 0);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                fraction = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        if (delta.Z == 0) {
            if (start.Z < Minimum.Z || start.Z > Maximum.Z) {
                fraction = 0;
                normal = Vector3.Zero;
                return false;
            }
        } else {
            float inverse = 1 / delta.Z;
            float first = (Minimum.Z - start.Z) * inverse;
            float second = (Maximum.Z - start.Z) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(0, 0, delta.Z > 0 ? -1 : 1);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                fraction = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        fraction = entry;
        return true;
    }

    public bool IntersectsRay(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        out float distance,
        out Vector3 normal
    ) {
        if (!Finite(origin)) throw new ArgumentOutOfRangeException(nameof(origin));
        if (!Finite(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (!float.IsFinite(maxDistance) || maxDistance < 0) throw new ArgumentOutOfRangeException(nameof(maxDistance));

        float entry = 0;
        float exit = maxDistance;
        normal = Vector3.Zero;

        if (direction.X == 0) {
            if (origin.X < Minimum.X || origin.X > Maximum.X) {
                distance = 0;
                return false;
            }
        } else {
            float inverse = 1 / direction.X;
            float first = (Minimum.X - origin.X) * inverse;
            float second = (Maximum.X - origin.X) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(direction.X > 0 ? -1 : 1, 0, 0);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                distance = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        if (direction.Y == 0) {
            if (origin.Y < Minimum.Y || origin.Y > Maximum.Y) {
                distance = 0;
                normal = Vector3.Zero;
                return false;
            }
        } else {
            float inverse = 1 / direction.Y;
            float first = (Minimum.Y - origin.Y) * inverse;
            float second = (Maximum.Y - origin.Y) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(0, direction.Y > 0 ? -1 : 1, 0);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                distance = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        if (direction.Z == 0) {
            if (origin.Z < Minimum.Z || origin.Z > Maximum.Z) {
                distance = 0;
                normal = Vector3.Zero;
                return false;
            }
        } else {
            float inverse = 1 / direction.Z;
            float first = (Minimum.Z - origin.Z) * inverse;
            float second = (Maximum.Z - origin.Z) * inverse;

            if (first > second) (first, second) = (second, first);
            if (first > entry) {
                entry = first;
                normal = new Vector3(0, 0, direction.Z > 0 ? -1 : 1);
            }

            exit = Math.Min(exit, second);
            if (entry > exit) {
                distance = 0;
                normal = Vector3.Zero;
                return false;
            }
        }

        distance = entry;
        return true;
    }

    static bool Finite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
