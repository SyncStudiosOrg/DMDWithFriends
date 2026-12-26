using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using UnityEngine;

namespace DMDWithFriends.Net
{
    public class RemoteAvatar : MonoBehaviour
    {

        private const float InterpolationDelay = NetConfig.InputInterval;
        private const float TeleportDistance = 8f;

        private Entity? _entity;
        private Behaviour_Unit? _unit;

        private Vector2 _fromPos, _toPos;
        private Vector2 _heading = Vector2.down;
        private float _lerpStart, _lerpEnd;
        private bool _moving;
        private bool _hasState;
        private float _speed;

        public string CharacterCode { get; private set; } = string.Empty;

        public void Bind(Entity entity, string characterCode)
        {
            _entity = entity;
            _unit = entity.GetComponent<Behaviour_Unit>();
            CharacterCode = characterCode;

            _fromPos = _toPos = entity.Position;
            _lerpStart = _lerpEnd = Time.time;

            PlayerRegistry.Register(this);
        }
        
        private readonly System.Collections.Generic.List<GameObject> _owned =
            new System.Collections.Generic.List<GameObject>();

        public void AttachOwnedObject(GameObject go)
        {
            if (go != null) _owned.Add(go);
        }

        private void OnDestroy()
        {
            PlayerRegistry.Unregister(this);

            foreach (GameObject go in _owned)
            {
                if (go != null) Destroy(go);
            }
            _owned.Clear();
        }

        public void ApplyState(Vector2 position, Vector2 heading, bool moving)
        {
            if (!_entity) return;

            _heading = heading;
            _moving = moving;

            if (!_hasState || Vector2.Distance(_toPos, position) > TeleportDistance)
            {
                _fromPos = _toPos = position;
                _lerpStart = _lerpEnd = Time.time;
                _hasState = true;
                _speed = 0f;
                SetPosition(position);
                return;
            }

            _fromPos = CurrentPosition();
            _toPos = position;
            _lerpStart = Time.time;
            _lerpEnd = Time.time + InterpolationDelay;
            _speed = Vector2.Distance(_fromPos, _toPos) / Mathf.Max(InterpolationDelay, 0.0001f);
        }

        private Vector2 CurrentPosition()
        {
            if (_lerpEnd <= _lerpStart) return _toPos;
            float t = Mathf.Clamp01((Time.time - _lerpStart) / (_lerpEnd - _lerpStart));
            return Vector2.Lerp(_fromPos, _toPos, t);
        }

        private void SetPosition(Vector2 pos)
        {
            if (_unit != null) _unit.SetPosition(pos);
            else if (_entity != null) _entity.Position = pos;
        }

        private void Update()
        {
            if (!_entity || !_hasState) return;

            SetPosition(CurrentPosition());

            if (_unit)
            {
                if (_heading.sqrMagnitude > 0.0001f) _unit.Heading = _heading.normalized;

                var anims = _unit.Animations;
                if (anims != null)
                {
                    anims.SetIsWalking(_moving);
                    anims.SetMovementSpeed(_moving ? _speed : 0f);
                }
            }
        }
    }
}
