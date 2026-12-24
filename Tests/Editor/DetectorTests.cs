using DocMe.HideIslands.Tests;
using NUnit.Framework;
using UnityEngine;

namespace DocMe.EyeInstaller.Tests
{
    public class DetectorTests
    {
        [TestCase("Eye_L", "L")]
        [TestCase("Eye_R", "R")]
        [TestCase("eye.r", "R")]
        [TestCase("EyeL", "L")]
        [TestCase("eyer", "R")]
        [TestCase("LeftEye", "L")]
        [TestCase("Right Eye", "R")]
        [TestCase("Eye_L.001", "L")]
        [TestCase("EyeLJoint", "L")]
        [TestCase("L_Eye", "L")]
        [TestCase("J_Adj_R_FaceEye", "R")]
        [TestCase("Eyes_L_end", "L")]
        [TestCase("Eye_Root", null)]
        [TestCase("EyeRoot", null)]
        [TestCase("EyeLookAt", null)]
        [TestCase("eye_rig", null)]
        [TestCase("Eyelid_L", null)]
        [TestCase("Ear_L", null)]
        public void TheSideComesFromAWordOrLetterOfItsOwn(string bone, string side) => Assert.AreEqual(side, EyeAvatarDetector.EyeSide(bone));

        [Test]
        public void ABoneThatMovesAMeshBeatsAHelper()
        {
            using (var a = new TestAvatar())
            {
                var helper = new GameObject("Eye_L").transform;
                helper.SetParent(a.root.transform, false);
                helper.SetAsFirstSibling();
                Assert.AreNotSame(helper, a.Detect().Find(d => d.label == "L").bone);
            }
        }

        [Test]
        public void ASwitchedOffAvatarKeepsItsHumanoidBones()
        {
            using (var rig = new HumanRig())
            {
                var outfit = new GameObject("Outfit").transform;
                outfit.SetParent(rig.root.transform, false);
                outfit.SetAsFirstSibling();
                var inner = outfit;
                for (int i = 0; i < 5; i++) { var next = new GameObject("Bone" + i).transform; next.SetParent(inner, false); inner = next; }
                new GameObject("Head").transform.SetParent(inner, false);

                foreach (bool on in new[] { true, false })
                {
                    rig.root.SetActive(on);
                    Assert.AreSame(rig.head, EyeAvatarDetector.HumanBone(rig.root, HumanBodyBones.Head), on ? "on" : "off");
                    Assert.AreSame(rig.leftEye, EyeAvatarDetector.HumanBone(rig.root, HumanBodyBones.LeftEye), on ? "on" : "off");
                    Assert.AreSame(rig.rightEye, EyeAvatarDetector.HumanBone(rig.root, HumanBodyBones.RightEye), on ? "on" : "off");
                    Assert.IsNull(EyeAvatarDetector.HumanBone(rig.root, HumanBodyBones.Jaw), "not mapped");
                }
            }
        }
    }
}
