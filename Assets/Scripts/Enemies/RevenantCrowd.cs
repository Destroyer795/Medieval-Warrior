using UnityEngine;
using UnityEngine.AI;

// NavMesh avoidance steers around neighbours. This swept body test also
// stops direct movement (breach rushes, charges and shoves) at first contact.
internal static class RevenantCrowd
{
    internal static Vector3 ClipMove(EnemyController mover, Vector3 from, Vector3 motion, bool slide = false)
    {
        var step = new Vector2(motion.x, motion.z);
        float length = step.magnitude;
        if (length < .0001f || !mover.SolidBody) return motion;
        Vector2 direction = step / length;
        Vector2 normal = Vector2.zero;
        float open = length;
        foreach (var other in EnemyController.All)
        {
            if (other == null || other == mover || !(other.SolidBody || other.Emerging)) continue;
            Vector3 at = other.SpawnFoot;
            if (at.y >= Mathf.Max(from.y, from.y + motion.y) + mover.BodyHeight - .25f ||
                at.y + other.BodyHeight - .25f <= Mathf.Min(from.y, from.y + motion.y)) continue;
            var offset = new Vector2(from.x - at.x, from.z - at.z);
            float radius = mover.BodyRadius + other.BodyRadius + .015f;
            float approach = Vector2.Dot(offset, direction);
            if (approach >= 0) continue;
            float gap = offset.sqrMagnitude - radius * radius;
            float hit = approach * approach - gap;
            if (hit < 0) continue;
            float contact = Mathf.Max(0f, -approach - Mathf.Sqrt(hit) - .005f);
            if (contact >= open) continue;
            open = contact;
            normal = (offset + direction * contact).normalized;
        }
        Vector3 allowed = motion * (open / length);
        if (!slide || open >= length || normal == Vector2.zero) return allowed;
        Vector3 remaining = motion - allowed;
        Vector3 tangent = Vector3.ProjectOnPlane(remaining, new Vector3(normal.x, 0, normal.y));
        return allowed + ClipMove(mover, from + allowed, tangent);
    }

    internal static bool HasRoom(Vector3 at, float radius, float height, EnemyController ignore = null)
    {
        foreach (var other in EnemyController.All)
        {
            if (other == null || other == ignore || other.IsDead) continue;
            Vector3 feet = other.SpawnFoot;
            if (feet.y >= at.y + height - .25f || feet.y + other.BodyHeight - .25f <= at.y) continue;
            float dx = feet.x - at.x, dz = feet.z - at.z;
            float gap = radius + other.BodyRadius + .045f;
            if (dx * dx + dz * dz < gap * gap) return false;
        }
        return true;
    }

    internal static bool TryNavSpawn(Vector3 wanted, float scale, out Vector3 result)
    {
        float radius = .32f * scale, height = 1.8f * scale;
        result = wanted;
        if (HasRoom(wanted, radius, height)) return true;
        var path = new NavMeshPath();
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 137.5f * Mathf.Deg2Rad;
            float distance = i < 8 ? 1.05f : 2.1f;
            var probe = wanted + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
            if (!NavMesh.SamplePosition(probe, out var sample, .65f, NavMesh.AllAreas) ||
                Mathf.Abs(sample.position.y - wanted.y) > .55f || !HasRoom(sample.position, radius, height) ||
                !NavMesh.CalculatePath(wanted, sample.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;
            result = sample.position;
            return true;
        }
        return false;
    }
}
