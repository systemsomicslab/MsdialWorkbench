using Riken.Metabolomics.StructureFinder.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Riken.Metabolomics.StructureFinder.Property
{
    public class Fragment
    {
        private float exactMass; // hydrogen should be saturated.

        //general property
        private int treeDepth;
        private int parentFragmentID;
        private int productFragmentID;
        private double bondDissociationEnergy;

        private Dictionary<int, AtomProperty> atomDictionary;
        private Dictionary<int, BondProperty> bondDictionary;

		private Dictionary<int, AtomProperty> cleavedAtomDictionary; // index is defined by *bond* ID
        private Dictionary<int, BondProperty> cleavedBondDictionary; // index is defined by bond ID

        public Fragment(int treeDepth, int parentFragmentID, int productFragmentID, 
		                Dictionary<int, AtomProperty> atomDictionary, Dictionary<int, BondProperty> bondDictionary, 
		                Dictionary<int, AtomProperty> cleavedAtomDictionary, Dictionary<int, BondProperty> cleavedBondDictionary)
        {
            this.treeDepth = treeDepth;
            this.parentFragmentID = parentFragmentID;
            this.productFragmentID = productFragmentID;

            this.atomDictionary = atomDictionary;
            this.bondDictionary = bondDictionary;

			this.cleavedAtomDictionary = cleavedAtomDictionary;
			this.cleavedBondDictionary = cleavedBondDictionary;

            this.exactMass = atomDictionary.Sum(n => n.Value.AtomMass);
            this.bondDissociationEnergy = BondEnergyCalculator.TotalBondEnergy(cleavedBondDictionary);
        }

		public Fragment()
		{
			this.atomDictionary = new Dictionary<int, AtomProperty>();
			this.bondDictionary = new Dictionary<int, BondProperty>();

			this.cleavedAtomDictionary = new Dictionary<int, AtomProperty>();
			this.cleavedBondDictionary = new Dictionary<int, BondProperty>();
		}

        // A structure above 800 Da has thousands of fragments of a hundred atoms and bonds, and only the few that are
        // matched to a peak are read again. Fragments made by Pack therefore keep their atoms and bonds as arrays, in
        // the order they were found, and build the dictionaries when they are asked for.
        private AtomProperty[] packedAtoms;
        private BondProperty[] packedBonds;
        private int[] heavyAtomIDs;

        /// <summary>
        /// Copies a fragment that was built in dictionaries used again for the next one.
        /// <paramref name="heavyAtomIDs"/> are the IDs of its atoms except hydrogens, in ascending order.
        /// </summary>
        internal static Fragment Pack(Fragment source, int[] heavyAtomIDs)
        {
            return new Fragment(source, heavyAtomIDs);
        }

        private Fragment(Fragment source, int[] heavyAtomIDs)
        {
            packedAtoms = new AtomProperty[source.atomDictionary.Count];
            source.atomDictionary.Values.CopyTo(packedAtoms, 0);
            packedBonds = new BondProperty[source.bondDictionary.Count];
            source.bondDictionary.Values.CopyTo(packedBonds, 0);
            cleavedAtomDictionary = new Dictionary<int, AtomProperty>(source.cleavedAtomDictionary.Count);
            foreach (var pair in source.cleavedAtomDictionary) cleavedAtomDictionary.Add(pair.Key, pair.Value);
            cleavedBondDictionary = new Dictionary<int, BondProperty>(source.cleavedBondDictionary.Count);
            foreach (var pair in source.cleavedBondDictionary) cleavedBondDictionary.Add(pair.Key, pair.Value);
            this.heavyAtomIDs = heavyAtomIDs;
        }

        /// <summary>
        /// The IDs of the atoms except hydrogens, in ascending order.
        /// </summary>
        internal int[] HeavyAtomIDs
        {
            get
            {
                if (heavyAtomIDs == null) heavyAtomIDs = GetHeavyAtomIDs(AtomDictionary);
                return heavyAtomIDs;
            }
        }

        internal static int[] GetHeavyAtomIDs(Dictionary<int, AtomProperty> atomDictionary)
        {
            var count = 0;
            foreach (var atom in atomDictionary.Values) if (atom.AtomString != "H") count++;
            var ids = new int[count];
            count = 0;
            foreach (var pair in atomDictionary) if (pair.Value.AtomString != "H") ids[count++] = pair.Key;
            Array.Sort(ids);
            return ids;
        }

        #region prop
        public float ExactMass
        {
            get { return exactMass; }
            set { exactMass = value; }
        }

        public int TreeDepth
        {
            get { return treeDepth; }
            set { treeDepth = value; }
        }

        public int ParentFragmentID
        {
            get { return parentFragmentID; }
            set { parentFragmentID = value; }
        }

        public int ProductFragmentID
        {
            get { return productFragmentID; }
            set { productFragmentID = value; }
        }

        public Dictionary<int, AtomProperty> AtomDictionary
        {
            get
            {
                if (atomDictionary == null && packedAtoms != null) {
                    atomDictionary = new Dictionary<int, AtomProperty>(packedAtoms.Length);
                    foreach (var atom in packedAtoms) atomDictionary.Add(atom.AtomID, atom);
                }
                return atomDictionary;
            }
            set { atomDictionary = value; packedAtoms = null; heavyAtomIDs = null; }
        }

        public Dictionary<int, BondProperty> BondDictionary
        {
            get
            {
                if (bondDictionary == null && packedBonds != null) {
                    bondDictionary = new Dictionary<int, BondProperty>(packedBonds.Length);
                    foreach (var bond in packedBonds) bondDictionary.Add(bond.BondID, bond);
                }
                return bondDictionary;
            }
            set { bondDictionary = value; packedBonds = null; }
        }

        public Dictionary<int, AtomProperty> CleavedAtomDictionary
        {
			get { return cleavedAtomDictionary; }
			set { cleavedAtomDictionary = value; }
        }

        public Dictionary<int, BondProperty> CleavedBondDictionary
        {
			get { return cleavedBondDictionary; }
			set { cleavedBondDictionary = value; }
        }

        public double BondDissociationEnergy {
            get {
                return bondDissociationEnergy;
            }

            set {
                bondDissociationEnergy = value;
            }
        }
        #endregion
    }
}
