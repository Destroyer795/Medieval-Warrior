using UnityEngine;

public static class Combat
{
    static readonly RaycastHit[] damageCover = new RaycastHit[24];

    internal static bool ClearDamagePath(Vector3 from, Vector3 to, Transform source = null,
        Transform target = null, bool bodiesBlock = false)
    {
        Vector3 offset = to - from;
        float length = offset.magnitude;
        if (length < .001f) return true;
        int count = Physics.RaycastNonAlloc(from, offset / length, damageCover, length,
            ~0, QueryTriggerInteraction.Ignore);
        if (count == damageCover.Length) return false;
        for (int i = 0; i < count; i++)
        {
            var hit = damageCover[i].transform;
            if ((source != null && hit.IsChildOf(source)) || (target != null && hit.IsChildOf(target))) continue;
            if (!bodiesBlock && (hit.GetComponentInParent<EnemyController>() != null ||
                hit.GetComponentInParent<PlayerHealth>() != null)) continue;
            return false;
        }
        return true;
    }

    // Area damage: hurts the knight AND other zombies (lure Bloaters into crowds).
    public static void Explode(Vector3 center, float radius, float damage, EnemyController source, Color tint)
    {
        FX.Explosion(center, radius * 0.5f, tint);
        AudioManager.PlayAt("explosion", center, 1f, 0.1f);

        var player = GameObject.FindWithTag("Player");
        if (player != null)
        {
            float d = Vector3.Distance(player.transform.position + Vector3.up, center);
            if (d < radius && ClearDamagePath(center, player.transform.position + Vector3.up,
                source != null ? source.transform : null, player.transform))
            {
                var ph = player.GetComponent<PlayerHealth>();
                float falloff = 1f - Mathf.Clamp01(d / radius) * 0.6f;
                if (ph != null)
                {
                    float before = ph.currentHealth;
                    ph.TakeDamage(damage * falloff, source != null ? source.transform : null, 10f * falloff, true);
                    if (ph.currentHealth < before) GameHUD.Announce("Bloater blast", new Color(1, .55f, .22f));
                }
            }
            FX.Shake(Mathf.Lerp(1f, 0.2f, Mathf.Clamp01(d / (radius * 4f))));
        }

        // copy: damage can kill zombies, which removes them from the list
        var zombies = EnemyController.All.ToArray();
        int killed = 0;
        foreach (var z in zombies)
        {
            if (z == null || z == source || z.IsDead) continue;
            Vector3 to = z.transform.position + Vector3.up - center;
            if (to.magnitude > radius || !ClearDamagePath(center, center + to,
                source != null ? source.transform : null, z.transform)) continue;
            float falloff = 1f - Mathf.Clamp01(to.magnitude / radius) * 0.5f;
            z.TakeDamage(damage * 0.25f * falloff, to.normalized, 9f * falloff);
            if (z.IsDead) killed++;
            if (GameManager.instance != null) GameManager.instance.RegisterExplosionHit(z);
        }
        if (killed >= 3 && source != null && source.type == ZombieType.Bloater) Feats.Unlock("chain_reaction");
    }

    public static Material ResourceMaterial(string name, Color fallback)
    {
        var m = Resources.Load<Material>("FX/" + name);
        if (m != null) return m;
        m = new Material(Shader.Find("Standard")) { color = fallback };
        return m;
    }
}
