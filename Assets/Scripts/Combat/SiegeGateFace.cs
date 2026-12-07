using UnityEngine;
using Random = UnityEngine.Random;

// Sample a point on the actual door. Reaching it is physical, with no queue
// or limit on how many nearby zombies can attack.
internal sealed class SiegeGateFace
{
    internal delegate bool PlaceFeet(Vector3 probe, out Vector3 position);

    readonly Transform frame;
    readonly BoxCollider[] leaves;
    readonly RaycastHit[] coverHits = new RaycastHit[16];

    internal SiegeGateFace(Transform frame, params BoxCollider[] leaves)
    {
        this.frame = frame;
        this.leaves = leaves;
    }

    internal bool TryChooseStance(EnemyController enemy, PlaceFeet place, out Vector3 stance)
    {
        stance = default;
        float reach = enemy.GateReach;
        Vector3 right = frame.right;
        Vector3 enemyPosition = enemy.transform.position;
        int nearestLeaf = 0;
        for (int i = 1; i < leaves.Length; i++)
            if ((leaves[i].ClosestPoint(enemyPosition) - enemyPosition).sqrMagnitude <
                (leaves[nearestLeaf].ClosestPoint(enemyPosition) - enemyPosition).sqrMagnitude) nearestLeaf = i;
        for (int attempt = 0; attempt < 16; attempt++)
        {
            var leaf = leaves[attempt < leaves.Length ? (nearestLeaf + attempt) % leaves.Length : Random.Range(0, leaves.Length)];
            Vector3 center = leaf.bounds.center;
            Bounds bounds = leaf.bounds;
            float halfWidth = Mathf.Abs(right.x) * bounds.extents.x + Mathf.Abs(right.z) * bounds.extents.z;
            // A front-rank zombie presses straight ahead. It does not try to
            // sidestep across the adjacent bodies to reach a random plank.
            float lateral = attempt < leaves.Length
                ? Mathf.Clamp(Vector3.Dot(enemyPosition - center, right), -.92f * halfWidth, .92f * halfWidth)
                : Random.Range(-.88f, .88f) * halfWidth;
            Vector3 probe = center + right * lateral;
            Vector3 face = leaf.ClosestPoint(probe + frame.forward * (bounds.extents.magnitude + 1f));
            if (!place(face + frame.forward * (reach * Random.Range(.70f, .86f)), out var candidate) ||
                !TryContact(candidate, enemy.GateHitHeight, reach, Vector3.zero, out _)) continue;
            stance = candidate;
            return true;
        }
        return false;
    }

    internal bool TryContact(EnemyController enemy, bool requireFacing, out Vector3 contact) =>
        TryContact(enemy.transform.position, enemy.GateHitHeight, enemy.GateReach,
            requireFacing ? enemy.transform.forward : Vector3.zero, out contact);

    bool TryContact(Vector3 feet, float height, float reach, Vector3 facing, out Vector3 contact)
    {
        contact = default;
        Vector3 origin = feet + Vector3.up * height;
        float nearest = reach;
        bool found = false;
        foreach (var leaf in leaves)
        {
            if (leaf == null || !leaf.enabled) continue;
            Vector3 surface = leaf.ClosestPoint(origin);
            Vector3 offset = surface - origin;
            float distance = offset.magnitude;
            if (distance < .04f || distance > nearest || Vector3.Dot(-offset, frame.forward) < .04f ||
                (facing != Vector3.zero && Vector3.Dot(facing, offset / distance) < .55f)) continue;
            // Confirm the leaf itself is hit, then reject any stone or solid
            // prop between the windup position and that physical contact.
            Vector3 direction = offset / distance;
            if (!leaf.Raycast(new Ray(origin, direction), out var hit, distance + .04f) ||
                !ClearToLeaf(origin, direction, hit.distance, leaf)) continue;
            found = true;
            nearest = hit.distance;
            contact = hit.point;
        }
        return found;
    }

    bool ClearToLeaf(Vector3 origin, Vector3 direction, float distance, Collider leaf)
    {
        int count = Physics.RaycastNonAlloc(origin, direction, coverHits, distance, ~0, QueryTriggerInteraction.Ignore);
        if (count == coverHits.Length) return false;
        for (int i = 0; i < count; i++)
        {
            Collider collider = coverHits[i].collider;
            if (collider != leaf && collider.GetComponentInParent<EnemyController>() == null &&
                collider.GetComponentInParent<PlayerHealth>() == null) return false;
        }
        return true;
    }
}
