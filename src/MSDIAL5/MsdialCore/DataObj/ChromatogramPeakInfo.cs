using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CompMs.Common.Components;
using CompMs.Common.Interfaces;

namespace CompMs.MsdialCore.DataObj
{
    public class ChromatogramPeakInfo : IChromatogramPeakFeature
    {
        public int FileID { get; }

        public int ChromScanIdLeft { get; set; }
        public int ChromScanIdTop { get; set; }
        public int ChromScanIdRight { get; set; }
        public ChromXs ChromXsLeft { get; set; }
        public ChromXs ChromXsTop { get; set; }
        public ChromXs ChromXsRight { get; set; }
        public double PeakHeightLeft {
            get => Chromatogram[ChromScanIdLeft].Intensity;
            set => throw new NotImplementedException();
        }
        public double PeakHeightTop {
            get => Chromatogram[ChromScanIdTop].Intensity;
            set => throw new NotImplementedException();
        }
        public double PeakHeightRight {
            get => Chromatogram[ChromScanIdRight].Intensity;
            set => throw new NotImplementedException();
        }
        public double PeakAreaAboveZero {
            get => throw new NotImplementedException();
            set => throw new NotImplementedException();
        }
        public double PeakAreaAboveBaseline {
            get => throw new NotImplementedException();
            set => throw new NotImplementedException();
        }
        public double Mass { get; set; }

        /// <summary>
        /// The points of the chromatogram as objects. They are made on the first use when the chromatogram was given as
        /// values, see <see cref="Points"/>.
        /// </summary>
        public ReadOnlyCollection<IChromatogramPeak> Chromatogram => _chromatogram ??= MakeChromatogram();
        private ReadOnlyCollection<IChromatogramPeak> _chromatogram;

        /// <summary>
        /// The points as values, null when the chromatogram was given as objects. An alignment makes one chromatogram for
        /// each cell of the result and only writes it to a file, so it never needs the objects.
        /// </summary>
        internal ValuePeak[] Points { get; }
        private readonly ChromXType _type;
        private readonly ChromXUnit _unit;

        public ChromatogramPeakInfo(int id, IEnumerable<IChromatogramPeak> chromatogram, float chromTop, float chromLeft, float chromRight) {
            var chroms = chromatogram?.OrderBy(x => x.ChromXs.Value).ToList() ?? new List<IChromatogramPeak>();
            _chromatogram = new ReadOnlyCollection<IChromatogramPeak>(chroms);

            FileID = id;
            ChromXsTop = new ChromXs(chromTop);
            ChromXsLeft = new ChromXs(chromLeft);
            ChromXsRight = new ChromXs(chromRight);
        }

        public ChromatogramPeakInfo(int id, IEnumerable<IChromatogramPeak> chromatogram, IChromX chromTop, IChromX chromLeft, IChromX chromRight) {
            var chroms = chromatogram?.OrderBy(x => x.ChromXs.Value).ToList() ?? new List<IChromatogramPeak>();
            _chromatogram = new ReadOnlyCollection<IChromatogramPeak>(chroms);

            FileID = id;
            ChromXsTop = new ChromXs(chromTop.Value, chromTop.Type, chromTop.Unit);
            ChromXsLeft = new ChromXs(chromLeft.Value, chromLeft.Type, chromLeft.Unit);
            ChromXsRight = new ChromXs(chromRight.Value, chromRight.Type, chromLeft.Unit);
        }

        /// <summary>
        /// The same as the public constructors with the points of <paramref name="chromatogram"/>, which are copied as
        /// values. <paramref name="chromatogram"/> can be disposed afterwards.
        /// </summary>
        public static ChromatogramPeakInfo FromChromatogram(int id, Chromatogram chromatogram, float chromTop, float chromLeft, float chromRight) {
            return new ChromatogramPeakInfo(id, chromatogram.AsValuePeakArray(), chromatogram.Type, chromatogram.Unit, chromTop, chromLeft, chromRight);
        }

        internal ChromatogramPeakInfo(int id, ValuePeak[] points, ChromXType type, ChromXUnit unit, float chromTop, float chromLeft, float chromRight) {
            Points = Sort(points);
            _type = type;
            _unit = unit;

            FileID = id;
            ChromXsTop = new ChromXs(chromTop);
            ChromXsLeft = new ChromXs(chromLeft);
            ChromXsRight = new ChromXs(chromRight);
        }

        private static ValuePeak[] Sort(ValuePeak[] points) {
            for (int i = 1; i < points.Length; i++) {
                if (points[i - 1].Time.CompareTo(points[i].Time) > 0) {
                    return points.OrderBy(point => point.Time).ToArray();
                }
            }
            return points;
        }

        private ReadOnlyCollection<IChromatogramPeak> MakeChromatogram() {
            var chroms = new List<IChromatogramPeak>(Points.Length);
            foreach (var point in Points) {
                chroms.Add(point.ConvertToChromatogramPeak(_type, _unit));
            }
            return new ReadOnlyCollection<IChromatogramPeak>(chroms);
        }

        public double PeakWidth() {
            return ChromXsRight.Value - ChromXsLeft.Value;
        }

        public double PeakWidth(ChromXType type) {
            switch (type) {
                case ChromXType.RT: return ChromXsRight.RT.Value - ChromXsLeft.RT.Value;
                case ChromXType.RI: return ChromXsRight.RI.Value - ChromXsLeft.RI.Value;
                case ChromXType.Mz: return ChromXsRight.Mz.Value - ChromXsLeft.Mz.Value;
                case ChromXType.Drift: return ChromXsRight.Drift.Value - ChromXsLeft.Drift.Value;
                default: return ChromXsRight.Value - ChromXsLeft.Value;
            }
        }
    }
}
