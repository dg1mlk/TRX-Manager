#nullable enable
using System;

namespace Ft991aBackup.Satellites
{
    /// <summary>Mittlere Bahnelemente eines Satelliten, wie sie AMSAT und Space-Track veröffentlichen (Grad, Umläufe je Tag).</summary>
    internal sealed record OrbitElements(string Name, int Norad, DateTime Epoch, double MeanMotion, double Eccentricity, double Inclination, double Node, double Perigee, double MeanAnomaly, double Bstar);

    /// <summary>Wo ein Satellit vom Standort aus steht. RateKmS: Änderung der Entfernung, positiv = entfernt sich.</summary>
    internal readonly record struct Look(double Azimuth, double Elevation, double RangeKm, double RateKmS);

    /// <summary>Eigener Standort auf dem Erdellipsoid (WGS 84), Höhe 0.</summary>
    internal sealed class Observer
    {
        internal readonly double X, Y, Z, SinLat, CosLat, SinLon, CosLon;

        internal Observer(double lat, double lon)
        {
            const double f = 1 / 298.257223563, e2 = f * (2 - f);
            (SinLat, CosLat) = Math.SinCos(lat * Math.PI / 180);
            (SinLon, CosLon) = Math.SinCos(lon * Math.PI / 180);
            double n = 6378.137 / Math.Sqrt(1 - e2 * SinLat * SinLat);
            (X, Y, Z) = (n * CosLat * CosLon, n * CosLat * SinLon, n * (1 - e2) * SinLat);
        }
    }

    /// <summary>
    /// Bahnrechnung SGP4 für erdnahe Satelliten (Umlauf unter 225 Minuten), nach Spacetrack Report No. 3 (Hoots, Roehrich 1980) und
    /// „Revisiting Spacetrack Report #3“ (Vallado u. a. 2006), Konstanten WGS 72. Hohe Bahnen (SDP4, z. B. QO-100) sind nicht enthalten.
    /// </summary>
    internal sealed class Sgp4
    {
        private const double Re = 6378.135, Mu = 398600.8, J2 = 0.001082616, J3 = -0.00000253881, J4 = -0.00000165597, J3oJ2 = J3 / J2;
        private const double Rad = Math.PI / 180, TwoPi = 2 * Math.PI, EarthRate = 7.292115146706979e-5;
        private static readonly double Xke = 60 / Math.Sqrt(Re * Re * Re / Mu);

        private readonly DateTime epoch;
        private readonly double e, inc, node, argp, mo, bstar, no, con41, x1mth2, x7thm1, sinI, cosI;
        private readonly double cc1, cc4, cc5, d2, d3, d4, t2, t3, t4, t5, eta, delmo, sinmo, omgcof, xmcof, nodecf, mdot, argpdot, nodedot, xlcof, aycof;
        private readonly bool simple;

        internal Sgp4(OrbitElements el)
        {
            if (!Supported(el)) throw new ArgumentException("Bahn nicht unterstützt: " + el.Name);
            epoch = el.Epoch;
            (e, inc, node, argp, mo, bstar) = (el.Eccentricity, el.Inclination * Rad, el.Node * Rad, el.Perigee * Rad, el.MeanAnomaly * Rad, el.Bstar);
            double kozai = el.MeanMotion * TwoPi / 1440;
            (sinI, cosI) = Math.SinCos(inc);
            double c2 = cosI * cosI, c4 = c2 * c2, om = 1 - e * e, rtom = Math.Sqrt(om);
            con41 = 3 * c2 - 1; x1mth2 = 1 - c2; x7thm1 = 7 * c2 - 1;
            double con42 = 1 - 5 * c2;

            double ak = Math.Pow(Xke / kozai, 2.0 / 3), d1 = 0.75 * J2 * con41 / (rtom * om), del = d1 / (ak * ak);
            double adel = ak * (1 - del * del - del * (1.0 / 3 + 134 * del * del / 81));
            no = kozai / (1 + d1 / (adel * adel));
            double ao = Math.Pow(Xke / no, 2.0 / 3), po = ao * om, rp = ao * (1 - e);
            simple = rp < 220 / Re + 1;

            double s = 78 / Re + 1, q = Math.Pow((120 - 78) / Re, 4), perigee = (rp - 1) * Re;
            if (perigee < 156)
            {
                double low = perigee < 98 ? 20 : perigee - 78;
                q = Math.Pow((120 - low) / Re, 4);
                s = low / Re + 1;
            }
            double pinv = 1 / (po * po), tsi = 1 / (ao - s);
            eta = ao * e * tsi;
            double eta2 = eta * eta, eeta = e * eta, psi = Math.Abs(1 - eta2), coef = q * Math.Pow(tsi, 4), coef1 = coef / Math.Pow(psi, 3.5);
            double cc2 = coef1 * no * (ao * (1 + 1.5 * eta2 + eeta * (4 + eta2)) + 0.375 * J2 * tsi / psi * con41 * (8 + 3 * eta2 * (8 + eta2)));
            cc1 = bstar * cc2;
            double cc3 = e > 1e-4 ? -2 * coef * tsi * J3oJ2 * no * sinI / e : 0;
            cc4 = 2 * no * coef1 * ao * om * (eta * (2 + 0.5 * eta2) + e * (0.5 + 2 * eta2) - J2 * tsi / (ao * psi)
                * (-3 * con41 * (1 - 2 * eeta + eta2 * (1.5 - 0.5 * eeta)) + 0.75 * x1mth2 * (2 * eta2 - eeta * (1 + eta2)) * Math.Cos(2 * argp)));
            cc5 = 2 * coef1 * ao * om * (1 + 2.75 * (eta2 + eeta) + eeta * eta2);
            double k1 = 1.5 * J2 * pinv * no, k2 = 0.5 * k1 * J2 * pinv, k3 = -0.46875 * J4 * pinv * pinv * no;
            mdot = no + 0.5 * k1 * rtom * con41 + 0.0625 * k2 * rtom * (13 - 78 * c2 + 137 * c4);
            argpdot = -0.5 * k1 * con42 + 0.0625 * k2 * (7 - 114 * c2 + 395 * c4) + k3 * (3 - 36 * c2 + 49 * c4);
            double xhdot = -k1 * cosI;
            nodedot = xhdot + (0.5 * k2 * (4 - 19 * c2) + 2 * k3 * (3 - 7 * c2)) * cosI;
            omgcof = bstar * cc3 * Math.Cos(argp);
            xmcof = e > 1e-4 ? -2.0 / 3 * coef * bstar / eeta : 0;
            nodecf = 3.5 * om * xhdot * cc1;
            t2 = 1.5 * cc1;
            xlcof = -0.25 * J3oJ2 * sinI * (3 + 5 * cosI) / (Math.Abs(1 + cosI) > 1.5e-12 ? 1 + cosI : 1.5e-12);
            aycof = -0.5 * J3oJ2 * sinI;
            delmo = Math.Pow(1 + eta * Math.Cos(mo), 3);
            sinmo = Math.Sin(mo);
            if (simple) return;
            double cc1sq = cc1 * cc1;
            d2 = 4 * ao * tsi * cc1sq;
            double k = d2 * tsi * cc1 / 3;
            d3 = (17 * ao + s) * k;
            d4 = 0.5 * k * ao * tsi * (221 * ao + 31 * s) * cc1;
            t3 = d2 + 2 * cc1sq;
            t4 = 0.25 * (3 * d3 + cc1 * (12 * d2 + 10 * cc1sq));
            t5 = 0.2 * (3 * d4 + 12 * cc1 * d3 + 6 * d2 * d2 + 15 * cc1sq * (2 * d2 + cc1sq));
        }

        /// <summary>Erdnahe Bahn mit brauchbaren Werten?</summary>
        internal static bool Supported(OrbitElements el) =>
            el.MeanMotion is > 6.4 and < 17.5 && el.Eccentricity is >= 0 and < 0.9 && double.IsFinite(el.Inclination + el.Node + el.Perigee + el.MeanAnomaly + el.Bstar) && Math.Abs(el.Bstar) < 1;

        /// <summary>Ort (km) und Geschwindigkeit (km/s) im Bezugssystem der Bahnelemente (TEME); false = abgestürzt oder Elemente unbrauchbar.</summary>
        internal bool Position(DateTime utc, double[] r, double[] v)
        {
            double t = (utc - epoch).TotalMinutes, tt = t * t;
            double xmdf = mo + mdot * t, am0 = argp + argpdot * t, mm = xmdf, nodem = node + nodedot * t + nodecf * tt;
            double ta = 1 - cc1 * t, te = bstar * cc4 * t, tl = t2 * tt;
            if (!simple)
            {
                double shift = omgcof * t + xmcof * (Math.Pow(1 + eta * Math.Cos(xmdf), 3) - delmo);
                mm = xmdf + shift;
                am0 -= shift;
                ta -= tt * (d2 + t * (d3 + t * d4));
                te += bstar * cc5 * (Math.Sin(mm) - sinmo);
                tl += tt * t * (t3 + t * (t4 + t * t5));
            }
            double am = Math.Pow(Xke / no, 2.0 / 3) * ta * ta, nm = Xke / Math.Pow(am, 1.5), em = e - te;
            if (!(em < 1) || em < -0.001 || !(am > 0.95) || ta <= 0) return false;
            em = Math.Max(em, 1e-6);
            mm += no * tl;

            double axnl = em * Math.Cos(am0), inv = 1 / (am * (1 - em * em)), aynl = em * Math.Sin(am0) + inv * aycof;
            double u = (mm + am0 + inv * xlcof * axnl) % TwoPi, eo = u, sinE = 0, cosE = 0;
            for (int i = 0; i < 10; i++)
            {
                (sinE, cosE) = Math.SinCos(eo);
                double step = (u - aynl * cosE + axnl * sinE - eo) / (1 - cosE * axnl - sinE * aynl);
                step = Math.Clamp(step, -0.95, 0.95);
                eo += step;
                if (Math.Abs(step) < 1e-12) break;
            }
            (sinE, cosE) = Math.SinCos(eo);
            double ecose = axnl * cosE + aynl * sinE, esine = axnl * sinE - aynl * cosE, el2 = axnl * axnl + aynl * aynl, pl = am * (1 - el2);
            if (pl < 0) return false;
            double rl = am * (1 - ecose), rdot = Math.Sqrt(am) * esine / rl, rvdot = Math.Sqrt(pl) / rl, beta = Math.Sqrt(1 - el2), k = esine / (1 + beta);
            double sinu = am / rl * (sinE - aynl - axnl * k), cosu = am / rl * (cosE - axnl + aynl * k), su = Math.Atan2(sinu, cosu);
            double sin2u = 2 * cosu * sinu, cos2u = 1 - 2 * sinu * sinu, p1 = 0.5 * J2 / pl, p2 = p1 / pl;
            double mrt = rl * (1 - 1.5 * p2 * beta * con41) + 0.5 * p1 * x1mth2 * cos2u;
            if (mrt < 1) return false;
            su -= 0.25 * p2 * x7thm1 * sin2u;
            var (sinN, cosN) = Math.SinCos(nodem + 1.5 * p2 * cosI * sin2u);
            var (sinInc, cosInc) = Math.SinCos(inc + 1.5 * p2 * cosI * sinI * cos2u);
            double mv = rdot - nm * p1 * x1mth2 * sin2u / Xke, rv = rvdot + nm * p1 * (x1mth2 * cos2u + 1.5 * con41) / Xke;
            var (sinS, cosS) = Math.SinCos(su);
            double xmx = -sinN * cosInc, xmy = cosN * cosInc, speed = Re * Xke / 60;
            double ux = xmx * sinS + cosN * cosS, uy = xmy * sinS + sinN * cosS, uz = sinInc * sinS;
            double vx = xmx * cosS - cosN * sinS, vy = xmy * cosS - sinN * sinS, vz = sinInc * cosS;
            (r[0], r[1], r[2]) = (mrt * ux * Re, mrt * uy * Re, mrt * uz * Re);
            (v[0], v[1], v[2]) = ((mv * ux + rv * vx) * speed, (mv * uy + rv * vy) * speed, (mv * uz + rv * vz) * speed);
            return true;
        }

        /// <summary>Richtung, Höhe, Entfernung und deren Änderung vom Standort aus; null, wenn die Bahn nicht mehr gilt.</summary>
        internal Look? At(DateTime utc, Observer o)
        {
            double[] r = new double[3], v = new double[3];
            if (!Position(utc, r, v)) return null;
            var (sg, cg) = Math.SinCos(Sidereal(utc));
            // mit der Erde drehen, dann vom Standort aus sehen; die Erddrehung steckt auch in der Geschwindigkeit
            double x = cg * r[0] + sg * r[1], y = cg * r[1] - sg * r[0];
            double dx = x - o.X, dy = y - o.Y, dz = r[2] - o.Z;
            double vx = cg * v[0] + sg * v[1] + EarthRate * y, vy = cg * v[1] - sg * v[0] - EarthRate * x;
            double range = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double flat = o.CosLon * dx + o.SinLon * dy;
            double east = o.CosLon * dy - o.SinLon * dx, north = o.CosLat * dz - o.SinLat * flat, up = o.CosLat * flat + o.SinLat * dz;
            double az = Math.Atan2(east, north) / Rad;
            return new Look(az < 0 ? az + 360 : az, Math.Asin(Math.Clamp(up / range, -1, 1)) / Rad, range, (dx * vx + dy * vy + dz * v[2]) / range);
        }

        /// <summary>Über welchem Ort der Satellit steht und wie hoch; null, wenn die Bahn nicht mehr gilt.</summary>
        internal GeoPoint? Below(DateTime utc)
        {
            double[] r = new double[3], v = new double[3];
            if (!Position(utc, r, v)) return null;
            double lon = (Math.Atan2(r[1], r[0]) - Sidereal(utc)) / Rad, flat = Math.Sqrt(r[0] * r[0] + r[1] * r[1]);
            return new GeoPoint(Math.Atan2(r[2], flat * (1 - 0.00669438)) / Rad, lon - 360 * Math.Floor((lon + 180) / 360), Math.Sqrt(flat * flat + r[2] * r[2]) - 6371);
        }

        /// <summary>Sternzeit in Greenwich (GMST 1982) im Bogenmaß.</summary>
        internal static double Sidereal(DateTime utc)
        {
            double t = ((utc - DateTime.UnixEpoch).TotalDays + 2440587.5 - 2451545) / 36525;
            double sec = 67310.54841 + t * (876600.0 * 3600 + 8640184.812866 + t * (0.093104 - t * 6.2e-6));
            double a = sec * Rad / 240 % TwoPi;
            return a < 0 ? a + TwoPi : a;
        }
    }
}
