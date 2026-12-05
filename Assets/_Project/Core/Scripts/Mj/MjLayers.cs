using Mujoco;

namespace PoBox.Mj
{
    /// <summary>
    /// Collision layers changed after compile, made to hold on MuJoCo 4.1 (the game's twin of Training/envs/layers.py).
    ///
    /// MuJoCo 4.1 also filters contacts by each body's contype/conaffinity, which the compiler sets to the OR of the
    /// body's geoms and nothing updates afterwards. A geom moved to a new layer at run time (a downed boxer's ghost layer
    /// 2, a leaving boxer's 16, the free-for-all's states, the crew's 8) then loses contacts the body's old masks do not
    /// allow: replayed in Python MuJoCo 4.1 with MjRing's writes (2026-12-05), a ghosted or leaving boxer's legs went
    /// through the canvas and its pelvis came to rest at 0.135 m (standing 0.777), and 0.776 with the masks recomputed.
    /// Call <see cref="SyncBodies"/> after every change to geom_contype / geom_conaffinity. Harmless on 3.x.
    /// </summary>
    public static unsafe class MjLayers
    {
        /// <summary>Sets each body's contype/conaffinity to the OR of its geoms', as the compiler does.</summary>
        public static void SyncBodies(MujocoLib.mjModel_* m)
        {
            if (m == null) return;
            int nbody = (int)m->nbody, ngeom = (int)m->ngeom;
            for (int b = 0; b < nbody; b++) { m->body_contype[b] = 0; m->body_conaffinity[b] = 0; }
            for (int g = 0; g < ngeom; g++)
            {
                int b = m->geom_bodyid[g];
                m->body_contype[b] |= m->geom_contype[g];
                m->body_conaffinity[b] |= m->geom_conaffinity[g];
            }
        }
    }
}
