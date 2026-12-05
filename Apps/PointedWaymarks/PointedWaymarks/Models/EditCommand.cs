#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace PointedWaymarks.Models
{
    public interface IEditCommand
    {
        string Description { get; }
        void Execute();
        void Undo();
    }

    public class UndoRedoManager : INotifyPropertyChanged
    {
        private readonly Stack<IEditCommand> _undoStack = new();
        private readonly Stack<IEditCommand> _redoStack = new();
        private readonly int _maxHistory;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? StateChanged;

        public UndoRedoManager(int maxHistory = 100)
        {
            _maxHistory = maxHistory;
        }

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public string CurrentUndoDescription => CanUndo ? _undoStack.Peek().Description : "Nothing to undo";
        public string CurrentRedoDescription => CanRedo ? _redoStack.Peek().Description : "Nothing to redo";

        public void ExecuteCommand(IEditCommand command)
        {
            command.Execute();
            _undoStack.Push(command);
            _redoStack.Clear();

            if (_undoStack.Count > _maxHistory)
            {
                // Prune oldest
                var list = _undoStack.ToList();
                list.RemoveAt(list.Count - 1);
                _undoStack.Clear();
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    _undoStack.Push(list[i]);
                }
            }

            NotifyState();
        }

        public void Undo()
        {
            if (!CanUndo) return;
            var command = _undoStack.Pop();
            command.Undo();
            _redoStack.Push(command);
            NotifyState();
        }

        public void Redo()
        {
            if (!CanRedo) return;
            var command = _redoStack.Pop();
            command.Execute();
            _undoStack.Push(command);
            NotifyState();
        }

        public void Clear()
        {
            _undoStack.Clear();
            _redoStack.Clear();
            NotifyState();
        }

        private void NotifyState()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanUndo)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRedo)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentUndoDescription)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentRedoDescription)));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public class MoveTrackPointsCommand : IEditCommand
    {
        private readonly TrackModel _track;
        private readonly List<(int Index, double OldLat, double OldLon, double NewLat, double NewLon)> _moves;
        private readonly Action? _onChanged;

        public string Description => _moves.Count == 1
            ? $"Move track point #{_moves[0].Index + 1}"
            : $"Move {_moves.Count} track points";

        public MoveTrackPointsCommand(TrackModel track, List<(int Index, double OldLat, double OldLon, double NewLat, double NewLon)> moves, Action? onChanged = null)
        {
            _track = track;
            _moves = moves;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            foreach (var m in _moves)
            {
                if (m.Index >= 0 && m.Index < _track.Points.Count)
                {
                    _track.Points[m.Index].Latitude = m.NewLat;
                    _track.Points[m.Index].Longitude = m.NewLon;
                }
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            foreach (var m in _moves)
            {
                if (m.Index >= 0 && m.Index < _track.Points.Count)
                {
                    _track.Points[m.Index].Latitude = m.OldLat;
                    _track.Points[m.Index].Longitude = m.OldLon;
                }
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }
    }

    public class InsertTrackPointCommand : IEditCommand
    {
        private readonly TrackModel _track;
        private readonly int _insertIndex;
        private readonly TrackPointModel _newPoint;
        private readonly Action? _onChanged;

        public string Description => $"Insert track point at position {_insertIndex + 1}";

        public InsertTrackPointCommand(TrackModel track, int insertIndex, TrackPointModel newPoint, Action? onChanged = null)
        {
            _track = track;
            _insertIndex = insertIndex;
            _newPoint = newPoint;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            int idx = Math.Clamp(_insertIndex, 0, _track.Points.Count);
            _track.Points.Insert(idx, _newPoint);
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            if (_insertIndex >= 0 && _insertIndex < _track.Points.Count)
            {
                _track.Points.RemoveAt(_insertIndex);
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }
    }

    public class DeleteTrackPointsCommand : IEditCommand
    {
        private readonly TrackModel _track;
        private readonly List<(int Index, TrackPointModel Point)> _deletedPoints;
        private readonly Action? _onChanged;

        public string Description => _deletedPoints.Count == 1
            ? $"Delete track point #{_deletedPoints[0].Index + 1}"
            : $"Delete {_deletedPoints.Count} track points";

        public DeleteTrackPointsCommand(TrackModel track, IEnumerable<(int Index, TrackPointModel Point)> deletedPoints, Action? onChanged = null)
        {
            _track = track;
            // Sort ascending for undo, descending for execute
            _deletedPoints = deletedPoints.OrderBy(p => p.Index).ToList();
            _onChanged = onChanged;
        }

        public void Execute()
        {
            // Remove in descending index order
            for (int i = _deletedPoints.Count - 1; i >= 0; i--)
            {
                int idx = _deletedPoints[i].Index;
                if (idx >= 0 && idx < _track.Points.Count)
                {
                    _track.Points.RemoveAt(idx);
                }
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            // Insert in ascending index order
            foreach (var item in _deletedPoints)
            {
                int idx = Math.Clamp(item.Index, 0, _track.Points.Count);
                _track.Points.Insert(idx, item.Point);
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }
    }

    public class MoveWaypointCommand : IEditCommand
    {
        private readonly WaypointModel _waypoint;
        private readonly double _oldLat, _oldLon;
        private readonly double _newLat, _newLon;
        private readonly Action? _onChanged;

        public string Description => $"Move waypoint '{_waypoint.Name}'";

        public MoveWaypointCommand(WaypointModel waypoint, double oldLat, double oldLon, double newLat, double newLon, Action? onChanged = null)
        {
            _waypoint = waypoint;
            _oldLat = oldLat;
            _oldLon = oldLon;
            _newLat = newLat;
            _newLon = newLon;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            _waypoint.Latitude = _newLat;
            _waypoint.Longitude = _newLon;
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            _waypoint.Latitude = _oldLat;
            _waypoint.Longitude = _oldLon;
            _onChanged?.Invoke();
        }
    }

    public class AddWaypointCommand : IEditCommand
    {
        private readonly TrackDocument _document;
        private readonly WaypointModel _waypoint;
        private readonly Action? _onExecute;
        private readonly Action? _onUndo;

        public string Description => $"Add waypoint '{_waypoint.Name}'";

        public AddWaypointCommand(TrackDocument document, WaypointModel waypoint, Action? onChanged = null)
            : this(document, waypoint, onChanged, onChanged)
        {
        }

        public AddWaypointCommand(TrackDocument document, WaypointModel waypoint, Action? onExecute, Action? onUndo)
        {
            _document = document;
            _waypoint = waypoint;
            _onExecute = onExecute;
            _onUndo = onUndo;
        }

        public void Execute()
        {
            _document.Waypoints.Add(_waypoint);
            _document.NotifyStructureChanged();
            _onExecute?.Invoke();
        }

        public void Undo()
        {
            _document.Waypoints.Remove(_waypoint);
            _document.NotifyStructureChanged();
            _onUndo?.Invoke();
        }
    }

    public class DeleteWaypointCommand : IEditCommand
    {
        private readonly TrackDocument _document;
        private readonly WaypointModel _waypoint;
        private readonly int _originalIndex;
        private readonly Action? _onExecute;
        private readonly Action? _onUndo;

        public string Description => $"Delete waypoint '{_waypoint.Name}'";

        public DeleteWaypointCommand(TrackDocument document, WaypointModel waypoint, Action? onChanged = null)
            : this(document, waypoint, onChanged, onChanged)
        {
        }

        public DeleteWaypointCommand(TrackDocument document, WaypointModel waypoint, Action? onExecute, Action? onUndo)
        {
            _document = document;
            _waypoint = waypoint;
            _originalIndex = document.Waypoints.IndexOf(waypoint);
            _onExecute = onExecute;
            _onUndo = onUndo;
        }

        public void Execute()
        {
            _document.Waypoints.Remove(_waypoint);
            _document.NotifyStructureChanged();
            _onExecute?.Invoke();
        }

        public void Undo()
        {
            int idx = Math.Clamp(_originalIndex, 0, _document.Waypoints.Count);
            _document.Waypoints.Insert(idx, _waypoint);
            _document.NotifyStructureChanged();
            _onUndo?.Invoke();
        }
    }

    public class EditWaypointMetadataCommand : IEditCommand
    {
        private readonly WaypointModel _waypoint;
        private readonly WaypointModel _oldState;
        private readonly WaypointModel _newState;
        private readonly Action? _onChanged;

        public string Description => $"Edit waypoint '{_newState.Name}' metadata";

        public EditWaypointMetadataCommand(WaypointModel waypoint, WaypointModel oldState, WaypointModel newState, Action? onChanged = null)
        {
            _waypoint = waypoint;
            _oldState = oldState;
            _newState = newState;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            ApplyState(_newState);
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            ApplyState(_oldState);
            _onChanged?.Invoke();
        }

        private void ApplyState(WaypointModel s)
        {
            _waypoint.Name = s.Name;
            _waypoint.Description = s.Description;
            _waypoint.Comment = s.Comment;
            _waypoint.Symbol = s.Symbol;
            _waypoint.Latitude = s.Latitude;
            _waypoint.Longitude = s.Longitude;
            _waypoint.ElevationInMeters = s.ElevationInMeters;
            _waypoint.TimestampUtc = s.TimestampUtc;
            _waypoint.Type = s.Type;
        }
    }

    public class ReverseTrackCommand : IEditCommand
    {
        private readonly TrackModel _track;
        private readonly Action? _onChanged;

        public string Description => $"Reverse track '{_track.Name}' direction";

        public ReverseTrackCommand(TrackModel track, Action? onChanged = null)
        {
            _track = track;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            Reverse();
        }

        public void Undo()
        {
            Reverse();
        }

        private void Reverse()
        {
            var reversed = _track.Points.Reverse().ToList();
            _track.Points.Clear();
            foreach (var p in reversed)
            {
                _track.Points.Add(p);
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }
    }

    public class SplitTrackCommand : IEditCommand
    {
        private readonly TrackDocument _document;
        private readonly TrackModel _originalTrack;
        private readonly int _splitIndex;
        private readonly TrackModel _newSecondTrack;
        private readonly List<TrackPointModel> _removedPoints;
        private readonly Action? _onChanged;

        public string Description => $"Split track '{_originalTrack.Name}' at point #{_splitIndex + 1}";

        public SplitTrackCommand(TrackDocument document, TrackModel originalTrack, int splitIndex, Action? onChanged = null)
        {
            _document = document;
            _originalTrack = originalTrack;
            _splitIndex = splitIndex;
            _onChanged = onChanged;

            _removedPoints = originalTrack.Points.Skip(splitIndex).ToList();
            _newSecondTrack = new TrackModel
            {
                Name = $"{originalTrack.Name} (Part 2)",
                Color = originalTrack.Color,
                Description = $"Split from {originalTrack.Name}"
            };
            foreach (var p in _removedPoints)
            {
                _newSecondTrack.Points.Add(p.Clone());
            }
            _newSecondTrack.RecalculateStatistics();
        }

        public void Execute()
        {
            while (_originalTrack.Points.Count > _splitIndex)
            {
                _originalTrack.Points.RemoveAt(_originalTrack.Points.Count - 1);
            }
            _originalTrack.RecalculateStatistics();

            int insertIdx = _document.Tracks.IndexOf(_originalTrack) + 1;
            if (insertIdx <= 0 || insertIdx > _document.Tracks.Count) insertIdx = _document.Tracks.Count;
            _document.Tracks.Insert(insertIdx, _newSecondTrack);
            _document.NotifyStructureChanged();
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            _document.Tracks.Remove(_newSecondTrack);
            foreach (var p in _removedPoints)
            {
                _originalTrack.Points.Add(p);
            }
            _originalTrack.RecalculateStatistics();
            _document.NotifyStructureChanged();
            _onChanged?.Invoke();
        }
    }

    public class ReplaceTrackPointsCommand : IEditCommand
    {
        private readonly TrackModel _track;
        private readonly List<TrackPointModel> _oldPoints;
        private readonly List<TrackPointModel> _newPoints;
        private readonly string _description;
        private readonly Action? _onChanged;

        public string Description => _description;

        public ReplaceTrackPointsCommand(
            TrackModel track,
            List<TrackPointModel> oldPoints,
            List<TrackPointModel> newPoints,
            string description,
            Action? onChanged = null)
        {
            _track = track;
            _oldPoints = oldPoints.Select(p => p.Clone()).ToList();
            _newPoints = newPoints.Select(p => p.Clone()).ToList();
            _description = description;
            _onChanged = onChanged;
        }

        public void Execute()
        {
            _track.Points.Clear();
            foreach (var p in _newPoints)
            {
                _track.Points.Add(p.Clone());
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }

        public void Undo()
        {
            _track.Points.Clear();
            foreach (var p in _oldPoints)
            {
                _track.Points.Add(p.Clone());
            }
            _track.RecalculateStatistics();
            _onChanged?.Invoke();
        }
    }
}
