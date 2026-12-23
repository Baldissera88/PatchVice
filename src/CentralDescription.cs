namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // One of the three role groups. Id is the object id of the Entra group; empty for a group of Active Directory.
    public sealed class CentralGroupRef
    {
        public string Id = "";
        public string Name = "";
    }

    // config/PatchVice-central.json, schema 1: what an administrator's PC needs to know about a store.
    // {"schema":1,"name":"...","tenantId":"...","clientId":"...","groups":{"admins":{"id":"...","name":"..."},"operators":{...},"readers":{...}}}
    public sealed class CentralDescription
    {
        public const int Schema = 1;
        public const int MaxBytes = 16 * 1024;
        public const int MaxName = 256;

        public string Name = "";
        // Empty for a file share.
        public string TenantId = "";
        public string ClientId = "";
        public CentralGroupRef Admins = new CentralGroupRef();
        public CentralGroupRef Operators = new CentralGroupRef();
        public CentralGroupRef Readers = new CentralGroupRef();

        // The strict reader. Null and an error sentence for any other shape.
        public static CentralDescription Parse(string text, out string error)
        {
            error = "The description of the central store (" + CentralNames.Description + ") is not valid.";
            if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) > MaxBytes) return null;
            string t = text.TrimStart('\uFEFF');
            int end;
            bool complete;
            Dictionary<string, object> d = Json.Parse(t, 0, true, out end, out complete) as Dictionary<string, object>;
            if (d == null || !complete || t.Substring(end).Trim().Length > 0) return null;
            if (!Only(d, "schema", "name", "tenantId", "clientId", "groups")) return null;
            long? schema = Json.Long(Json.Get(d, "schema"));
            if (!schema.HasValue || schema.Value != Schema) return null;
            CentralDescription c = new CentralDescription();
            Dictionary<string, object> groups = Json.Get(d, "groups") as Dictionary<string, object>;
            if (groups == null || !Only(groups, "admins", "operators", "readers")) return null;
            if (!Str(d, "name", out c.Name) || !Id(d, "tenantId", out c.TenantId) || !Id(d, "clientId", out c.ClientId)) return null;
            if (!Group(groups, "admins", c.Admins) || !Group(groups, "operators", c.Operators) || !Group(groups, "readers", c.Readers)) return null;
            error = null;
            return c;
        }

        public string ToJson()
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", Schema).Str("name", Name ?? "").Str("tenantId", TenantId ?? "").Str("clientId", ClientId ?? "").Begin("groups");
            Write(w, "admins", Admins);
            Write(w, "operators", Operators);
            Write(w, "readers", Readers);
            w.End().End();
            return w.ToString() + "\n";
        }

        static void Write(JsonWriter w, string key, CentralGroupRef g)
        {
            w.Begin(key).Str("id", g.Id ?? "").Str("name", g.Name ?? "").End();
        }

        static bool Only(Dictionary<string, object> d, params string[] names)
        {
            foreach (string k in d.Keys)
                if (Array.IndexOf(names, k) < 0) return false;
            return true;
        }

        static bool Str(Dictionary<string, object> d, string key, out string value)
        {
            value = Json.Get(d, key) as string;
            return value != null && value.Length <= MaxName && !HoldFeed.HasControl(value);
        }

        // A GUID, or empty.
        static bool Id(Dictionary<string, object> d, string key, out string value)
        {
            value = Json.Get(d, key) as string;
            if (value == null) return false;
            if (value.Length == 0) return true;
            value = Guids.Clean(value);
            return value != null;
        }

        static bool Group(Dictionary<string, object> groups, string key, CentralGroupRef g)
        {
            Dictionary<string, object> d = Json.Get(groups, key) as Dictionary<string, object>;
            return d != null && Only(d, "id", "name") && Id(d, "id", out g.Id) && Str(d, "name", out g.Name);
        }
    }
}
