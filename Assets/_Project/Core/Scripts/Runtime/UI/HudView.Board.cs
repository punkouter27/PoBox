using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Diag;
using PoBox.Fx;
using PoBox.League;
using PoBox.Mj;
using PoBox.Sim;
using static PoBox.UI.Ui;

namespace PoBox.UI
{
    /// <summary>The scoreboard and what is written over the picture: health bars, clock, the break card, the banner and the radar gun.</summary>
    public partial class HudView
    {
        void OnHit(HitEvent e)
        {
            if (e.clean && bout != null && e.attacker != null && bout.Phase == BoutPhase.Fight)
            {
                int who = e.attacker == bout.red ? 0 : 1;
                if (e.zone == PartKind.Head) _roundHead[who]++; else _roundBody[who]++;
                if (e.impulse > _roundBestHit.impulse) _roundBestHit = e;
            }
            Excitement ex = Excitement.Instance;
            // The radar gun: with STATS every hard clean punch; without, only the rare one far over the usual.
            float over = SettingsPage.Stats ? flashOverUsual : radarOverUsual;
            if (!e.clean || ex == null || e.impulse < ex.UsualImpulse * over || _flash == null) return;
            _flashPoint = e.point;
            _flashAt = Time.unscaledTime;
            _flash.text = $"{e.gloveSpeed * 3.6f:0} km/h";
        }

        Career _cupCache;
        bool _cupCacheLoaded;

        string Badge(Fighter f)
        {
            var human = f != null ? f.GetComponent<PlayerCommandInput>() : null;
            if (human != null && human.humanControlled) return human.playerSlot == 1 ? "P2" : "P1";
            // During an 8-person Cup bout, show each boxer's Cup seed (#1-#8) so it matches draw tiebreaker rules.
            if ((Career.Live || !string.IsNullOrEmpty(Career.ActiveStage)) && MatchSelection.Chosen)
            {
                if (!_cupCacheLoaded) { _cupCache = Career.Load(); _cupCacheLoaded = true; }
                if (_cupCache != null && bout != null)
                {
                    string id = f == bout.red ? MatchSelection.Red : f == bout.blue ? MatchSelection.Blue : null;
                    int seed = _cupCache.SeedOf(id);
                    if (seed >= 1 && seed <= Career.Size) return "#" + seed;
                }
            }
            // The plate has room for the name and a rank; the rating and the rest are on the walk-on card.
            if (league != null && league.Find(f.displayName) != null) return "#" + league.RankOf(f.displayName);
            return f.profile != null && f.profile.IsTrained ? "AI" : "BOT";
        }

        /// <summary>The line under a fighter's name on the walk-on card: rank, rating, record, weight, how long it trained.</summary>
        string WalkOnDetail(Fighter f)
        {
            var s = new System.Text.StringBuilder();
            LeagueTable.Row row = league != null ? league.Find(f.displayName) : null;
            if (row != null) s.Append($"#{league.RankOf(f.displayName)} · {row.elo:0} ELO · {row.wins}-{row.losses}-{row.draws}");
            if (f.totalMass > 0f) s.Append($"{(s.Length > 0 ? " · " : "")}{f.totalMass:0} kg");
            if (f.profile != null && f.profile.IsTrained) s.Append($" · GEN {f.profile.generation}");
            return s.ToString();
        }

        void RefreshBars()
        {
            Fighter red = bout.red, blue = bout.blue;
            if (red == null || blue == null) return;
            // GPU-composited scaleX fills (transform-origin 0% red / 100% blue): zero per-frame Yoga layout thrash.
            float redHp = Mathf.Clamp01(red.Health / 100f);
            float blueHp = Mathf.Clamp01(blue.Health / 100f);
            if (_redHp != null) _redHp.style.scale = new Scale(new Vector2(redHp, 1f));
            if (_blueHp != null) _blueHp.style.scale = new Scale(new Vector2(blueHp, 1f));
            if (_ghost[0] != null) _ghost[0].style.scale = new Scale(new Vector2(redHp, 1f));
            if (_ghost[1] != null) _ghost[1].style.scale = new Scale(new Vector2(blueHp, 1f));
        }

        void RefreshClock()
        {
            if (_round != null) _round.text = "R" + bout.Round;
            if (_clock != null) _clock.text = Bout.ClockText(bout.RoundTimeLeft);
            Fighter red = bout.red, blue = bout.blue;
            if (red == null || blue == null) return;
            int redHp = Mathf.CeilToInt(red.Health);
            int blueHp = Mathf.CeilToInt(blue.Health);
            SetPop(_redHpText, redHp.ToString());
            SetPop(_blueHpText, blueHp.ToString());
            string stage = !string.IsNullOrEmpty(Career.ActiveStage) ? Career.ActiveStage : "";
            string clock = bout.Phase == BoutPhase.Results
                ? (bout.Winner != null ? bout.Winner.displayName + " WINS" : "DRAW")
                : $"R{bout.Round} {Bout.ClockText(bout.RoundTimeLeft)}";
            WebNavBridge.SetMatch(stage, $"{red.displayName} {redHp}", $"{blueHp} {blue.displayName}", clock);
        }

        /// <summary>Between rounds: the cards as they stand, and landed of thrown, punches stopped and the share of the centre in the round just ended.</summary>
        void FillBreak()
        {
            RefreshBreakCountdown();
            for (int j = 0; j < Judges.Count; j++)
            {
                if (_breakCards[j] == null) continue;
                int r = bout.judges.total[j, 0], b = bout.judges.total[j, 1];
                Set(_breakScores[j], bout.judges.Card(j));
                _breakCards[j].EnableInClassList("judge--red", r > b);
                _breakCards[j].EnableInClassList("judge--blue", b > r);
            }
            for (int i = 0; i < 2; i++)
            {
                Fighter f = i == 0 ? bout.red : bout.blue;
                if (f == null) continue;
                Set(_breakLanded[i], $"{f.stats.landed - _roundStart[i].landed}/{f.stats.thrown - _roundStart[i].thrown}");
                Set(_breakBlocked[i], (f.stats.blocked - _roundStart[i].blocked).ToString());
            }
            for (int i = 0; i < 2; i++) Set(_breakSplit[i], $"{_roundHead[i]} / {_roundBody[i]}");
            HitEvent best = _roundBestHit;
            Set(_breakBest, best.attacker == null ? "" :
                $"PUNCH OF THE ROUND  {best.attacker.displayName} · {(best.hand < 0 ? "LEFT" : "RIGHT")} {PunchNames[(int)best.punch]} · {best.gloveSpeed * 3.6f:0} km/h · {best.impulse:0} N·s");
            float centre = bout.judges.LastCentreShare;
            Set(_breakCentre[0], $"{centre * 100f:0}%");
            Set(_breakCentre[1], $"{(1f - centre) * 100f:0}%");
        }

        void RefreshBreakCountdown()
        {
            if (bout == null || _breakTitle == null) return;
            int left = Mathf.CeilToInt(Mathf.Max(0f, bout.breakSeconds - bout.PhaseTime));
            Set(_breakTitle, left > 0 ? $"END OF ROUND {bout.Round} · NEXT IN {left}s" : $"END OF ROUND {bout.Round}");
        }

        /// <summary>Set, and if the number changed, swell it until the next tick.</summary>
        void SetPop(Label l, string text)
        {
            if (l == null || l.text == text) return;
            bool first = string.IsNullOrEmpty(l.text);
            l.text = text;
            if (!first) Pop(l);
        }

        void Pop(VisualElement e)
        {
            if (_popped.Contains(e)) return;
            e.AddToClassList("pop");
            _popped.Add(e);
        }

        void Unpop()
        {
            for (int i = 0; i < _popped.Count; i++) _popped[i].RemoveFromClassList("pop");
            _popped.Clear();
        }

        void RefreshOverlays(float now)
        {
            string banner = null;
            switch (bout.Phase)
            {
                case BoutPhase.Intro: banner = "ROUND " + bout.Round; break;
                case BoutPhase.Count: if (bout.Count > 0) banner = bout.Count.ToString(); break;
            }

            // The walk-on: red's name for the first half of it, blue's for the second.
            int walk = bout.Phase != BoutPhase.WalkOn ? -1 : bout.PhaseAge < bout.walkOnSeconds * 0.5f ? 0 : 1;
            if (walk != _walkShown && _walkOn != null)
            {
                _walkShown = walk;
                _walkOn.EnableInClassList("hidden", walk < 0);
                _walkOn.EnableInClassList("walkon--blue", walk == 1);
                Fighter f = walk == 0 ? bout.red : walk == 1 ? bout.blue : null;
                if (f != null)
                {
                    Set(_walkCorner, walk == 0 ? "RED CORNER" : "BLUE CORNER");
                    Set(_walkName, f.displayName);
                    Set(_walkDetail, WalkOnDetail(f));
                }
            }
            // The speed of a hard punch, rising via GPU-composited translate + opacity (zero layout reads/writes).
            if (_flash != null)
            {
                float age = now - _flashAt;
                Camera cam = director != null ? director.mainCamera : null;
                bool show = age < FlashSeconds && cam != null && _safe != null && !ResultsOpen && !MenuOpen;
                _flash.EnableInClassList("hidden", !show);
                if (show)
                {
                    Vector3 v = cam.WorldToViewportPoint(_flashPoint);
                    float areaW = _safeCachedWidth > 1f ? _safeCachedWidth : 1080f;
                    float areaH = _safeCachedHeight > 1f ? _safeCachedHeight : 1920f;
                    float tx = Mathf.Clamp(v.x * areaW - 100f, 0f, Mathf.Max(0f, areaW - 200f));
                    float ty = Mathf.Clamp((1f - v.y) * areaH - 90f - age * 60f, 0f, Mathf.Max(0f, areaH - 48f));
                    _flash.style.translate = new Translate(Length.Pixels(tx), Length.Pixels(ty));
                    _flash.style.opacity = Mathf.Clamp01((FlashSeconds - age) * 4f);
                }
            }
            if (_banner != null)
            {
                _banner.EnableInClassList("hidden", banner == null);
                _banner.EnableInClassList("banner--count", bout.Phase == BoutPhase.Count);
                if (banner != null) Set(_banner, banner);
            }
        }
    }
}
