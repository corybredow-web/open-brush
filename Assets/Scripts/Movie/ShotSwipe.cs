// Copyright 2026 The Open Brush Authors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//      http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
// Movie-making and animation video export features by Cory Bredow and Claude.

using System;

namespace TiltBrush.Movie
{
    /// Previous / next steps from a thumbstick or touchpad, with the feel of the Camera tool's
    /// style switching (MultiCamTool): a stick steps when pushed past the threshold and repeats
    /// after a delay while held; a pad steps after a swipe of that length. Pure, for tests.
    public class ShotSwipe
    {
        public const float DefaultTrigger = 0.25f;
        public const float DefaultRepeatDelay = 0.25f;

        private readonly float m_Trigger;
        private readonly float m_RepeatDelay;
        private float m_T;
        private float m_Timer;

        public ShotSwipe(float trigger = DefaultTrigger, float repeatDelay = DefaultRepeatDelay)
        {
            m_Trigger = trigger;
            m_RepeatDelay = repeatDelay;
        }

        /// One frame. active: the stick or pad is being touched. amount: the scroll amount
        /// (a stick's displacement, or a pad's movement this frame). Returns -1, 0 or +1.
        public int Update(bool active, bool isStick, float amount, float deltaTime)
        {
            if (!active)
            {
                m_T = 0;
                m_Timer = 0;
                return 0;
            }
            if (isStick)
            {
                m_Timer -= deltaTime;
                if (m_Timer <= 0)
                {
                    m_T = amount;
                }
            }
            else
            {
                m_T -= amount;
            }
            if (Math.Abs(m_T) > m_Trigger)
            {
                int step = m_T > 0 ? +1 : -1;
                m_T = 0;
                m_Timer = m_RepeatDelay;
                return step;
            }
            return 0;
        }
    }
}
