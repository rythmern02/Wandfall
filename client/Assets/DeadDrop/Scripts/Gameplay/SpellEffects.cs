using UnityEngine;

namespace DeadDrop.Gameplay
{
    sealed class SpellEffects
    {
        readonly LineRenderer bolt;
        readonly Transform ward;
        readonly Material source, wardMaterial;
        double boltUntil;
        public SpellEffects(Transform owner, Material light)
        {
            source = new Material(light);
            source.SetColor("_BaseColor", new Color(.39f, .97f, 1f));
            source.SetColor("_EmissionColor", new Color(.26f, .86f, 1f) * 2.7f);
            wardMaterial = new Material(light);
            wardMaterial.SetColor("_BaseColor", new Color(.58f, .54f, 1f));
            wardMaterial.SetColor("_EmissionColor", new Color(.35f, .35f, 1f) * 2f);

            bolt = CreateLine("Spark tracer", owner, source, .034f, true);
            bolt.positionCount = 2;
            bolt.gameObject.SetActive(false);
            ward = new GameObject("Ward sigil").transform;
            ward.SetParent(owner, false);
            for (int band = 0; band < 3; band++)
            {
                var ring = CreateLine("Ward ring", ward, wardMaterial, band == 0 ? .023f : .014f, false);
                ring.loop = true;
                ring.positionCount = band == 0 ? 48 : 8;
                ring.transform.localRotation = Quaternion.Euler(band * 51f, band * 61f, band * 31f);
                for (int i = 0; i < ring.positionCount; i++)
                {
                    float angle = Mathf.PI * 2 * i / ring.positionCount;
                    ring.SetPosition(i, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (band == 0 ? 1.04f : .96f));
                }
            }
            ward.gameObject.SetActive(false);
        }

        static LineRenderer CreateLine(string name, Transform parent, Material material, float width, bool worldSpace)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.useWorldSpace = worldSpace;
            return line;
        }

        public void Spark(Vector3 sourcePosition, Vector3 point, double now)
        {
            bolt.SetPosition(0, sourcePosition);
            bolt.SetPosition(1, point);
            bolt.gameObject.SetActive(true);
            boltUntil = now + .13;
        }

        public void Update(Vector3 caster, bool shielding, double now)
        {
            if (bolt.gameObject.activeSelf && now >= boltUntil) bolt.gameObject.SetActive(false);
            if (ward.gameObject.activeSelf != shielding) ward.gameObject.SetActive(shielding);
            if (shielding)
            {
                ward.SetPositionAndRotation(caster + Vector3.up * .91f, Quaternion.Euler(0, (float)(now * 67 % 360), 0));
            }
        }

        public void Release()
        {
            Object.Destroy(source);
            Object.Destroy(wardMaterial);
        }
    }
}
