using UnityEngine;

namespace RollAboard.Game
{
    /// <summary>Takes a vehicle from the game's AI and physics, and gives it back.</summary>
    internal sealed class Handover
    {
        public readonly GroundVehicle Vehicle;
        private readonly RigidbodyInterpolation interpolation;

        public Handover(GroundVehicle vehicle)
        {
            Vehicle = vehicle;
            interpolation = vehicle.rb.interpolation;
            vehicle.StopImmediately();
            // Folds up anything that is only deployed while parked.
            vehicle.NetworknetworkStationary = false;
            vehicle.StowTurrets(true);
            // Not kinematic: the game stops sending positions to other players when it is.
            vehicle.rb.isKinematic = false;
            vehicle.rb.useGravity = false;
            vehicle.rb.interpolation = RigidbodyInterpolation.None;
            Hold();
        }

        public bool Lost => Vehicle == null || Vehicle.disabled;

        /// <summary>Repeated every frame, because a vehicle that was just unloaded switches itself back on.</summary>
        public void Hold()
        {
            if (Vehicle.enabled) Vehicle.enabled = false;
            if (Vehicle.gameObject.layer != PhysicsLayers.IgnoreCollisions) Vehicle.SetIntangible();
        }

        public void Move(Vector3 position, Quaternion rotation, float speed)
        {
            Hold();
            Vehicle.transform.SetPositionAndRotation(position, rotation);
            Vehicle.rb.linearVelocity = Vector3.zero;
            Vehicle.rb.angularVelocity = Vector3.zero;
            Vehicle.speed = speed;
            Vehicle.AnimateWheels(speed);
        }

        public void Release()
        {
            if (Lost) return;
            Hidden.Anchored.SetValue(Vehicle, false);
            Hidden.ResetStationary.SetValue(Vehicle, true);
            Vehicle.speed = 0f;
            Vehicle.rb.useGravity = true;
            Vehicle.rb.interpolation = interpolation;
            Vehicle.SetTangible();
            Vehicle.StowTurrets(false);
            Vehicle.enabled = true;
        }
    }
}
